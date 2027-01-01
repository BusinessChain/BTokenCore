using System.Net;


namespace BTokenCore;

internal abstract partial class Network
{
  internal Blockchain Blockchain;
  internal Configuration ConfigurationNetwork;

  protected ICommunication Communication;

  protected CancellationTokenSource CancellationStop = new();

  const int TIMESPAN_LOOP_PEER_CONNECTOR_SECONDS = 5;
  internal const int TIMEOUT_REQUEST_SECONDS = 60;

  protected object LOCK_Peers = new();
  protected List<Peer> Peers = new();
  protected HashSet<string> IPsHandshakeOutbound = new();

  protected HashSet<string> IPAddresses = new();
  protected HashSet<string> IPsPaused = new();
  protected const int COUNT_MAX_IP_ADDRESSES = 10_000;


  protected Network(
    Blockchain blockchain,
    ICommunication communication,
    Configuration configNetwork)
  {
    Blockchain = blockchain;
    Communication = communication;
    ConfigurationNetwork = configNetwork;

    Blockchain.OnBlockInserted += HandleBlockInserted;
  }

  internal virtual void Start()
  {
    StartPeerConnectorOutbound();
  }

  internal void Stop()
  {
    lock (LOCK_Peers)
    {
      CancellationStop.Cancel();

      foreach (Peer peer in Peers.ToList())
        peer.Dispose();
    }
  }

  internal bool IsPeerConnected()
  {
    lock (LOCK_Peers)
      return Peers.Count > 0;
  }

  void HandleBlockInserted(Block block)
  {
    if (!block.Header.IsParentNewest())
      return;

    lock (LOCK_Peers)
      foreach (Peer peer in Peers)
        HeadersMessage.SendHeaders(peer, new List<byte[]> { block.Header.Serialize() });
  }

  protected virtual void RemovePeer(Peer peer)
  {
    lock (LOCK_Peers)
      Peers.Remove(peer);
  }

  async Task StartPeerConnectorOutbound()
  {
    while (!CancellationStop.IsCancellationRequested)
    {
      int countPeersOutbound;
      List<string> iPsCandidate;

      lock (LOCK_Peers)
      {
        countPeersOutbound = Peers.Count(p => p.Connection == Peer.ConnectionType.OUTBOUND) + IPsHandshakeOutbound.Count;
        iPsCandidate = IPAddresses.Except(Peers.Select(p => p.GetIP())).Except(IPsHandshakeOutbound).Except(IPsPaused).ToList();
      }

      if (countPeersOutbound >= ConfigurationNetwork.CountMaxOutboundConnections)
      {
        await Task.Delay(1000 * TIMESPAN_LOOP_PEER_CONNECTOR_SECONDS).ConfigureAwait(false);
        continue;
      }

      string iP = iPsCandidate.Count == 0 ? null : await ChooseIPOutbound(iPsCandidate).ConfigureAwait(false);

      if (iP == null)
      {
        foreach (string seedAddress in ConfigurationNetwork.SeedAddresses)
        {
          try
          {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(seedAddress).ConfigureAwait(false);

            lock (LOCK_Peers)
              IPAddresses.UnionWith(addresses.Select(x => x.ToString()));
          }
          catch
          { }
        }

        await Task.Delay(1000).ConfigureAwait(false);
        continue;
      }

      lock (LOCK_Peers)
        IPsHandshakeOutbound.Add(iP);

      StartPeerOutbound(iP);
    }
  }

  protected virtual async Task<string> ChooseIPOutbound(List<string> iPsCandidate)
  {
    return iPsCandidate[Random.Shared.Next(iPsCandidate.Count)];
  }

  async Task StartPeerOutbound(string iP)
  {
    ISocketCommunication socketCommunication = null;
    Peer peer = null;

    try
    {
      socketCommunication = Communication.GetSocketCommunication(ConfigurationNetwork.Port, iP);

      peer = CreatePeer(socketCommunication, Peer.ConnectionType.OUTBOUND);

      using (CancellationStop.Token.Register(socketCommunication.Dispose))
        await peer.Start(await Blockchain.RunLocked(Blockchain.GetHeight));

      lock (LOCK_Peers)
        if (CancellationStop.IsCancellationRequested)
          socketCommunication.Dispose();
        else if (!peer.IsDisposed)
          Peers.Add(peer);
    }
    catch
    {
      socketCommunication?.Dispose();

      HandleOutboundFailed(iP, peer);
    }
    finally
    {
      lock (LOCK_Peers)
        IPsHandshakeOutbound.Remove(iP);
    }
  }

  protected virtual async Task HandleOutboundFailed(string iP, Peer peer)
  {
    lock (LOCK_Peers)
      IPAddresses.Remove(iP);
  }

  protected abstract Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection);
}