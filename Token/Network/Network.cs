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
  HashSet<string> IPsHandshakeOutbound = new();
  protected HashSet<byte[]> HashesOwn = new(new EqualityComparerByteArray());

  protected HashSet<string> IPAddresses = new();
  const int COUNT_MAX_IP_ADDRESSES = 10_000;

  const int COUNT_MAX_RECORDS = 16;
  protected List<(byte[] hash, List<(string iPPeer, int length)> parts)> BlocksDelivered = new();
  protected List<(byte[] hash, List<string> iPsPeers)> TXsSent = new();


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

  internal List<Dictionary<string, object>> GetSnapshotState()
  {
    lock (LOCK_Peers)
      return Peers.Select(peer => new Dictionary<string, object>
      {
        ["ip"] = peer.GetIP(),
        ["connection"] = peer.Connection.ToString(),
        ["stateCurrent"] = peer.StateCurrent.ToString(),
        ["isDisposed"] = peer.IsDisposed,
        ["timeConnected"] = peer.TimeConnected.ToString("o"),
        ["messages"] = peer.MessagesByCommand.ToDictionary(m => m.Key, m => m.Value.DOSMonitor.GetSnapshotState())
      }).ToList();
  }

  protected static void AddRecord<T>(List<T> records, T record)
  {
    lock (records)
    {
      records.Add(record);

      if (records.Count > COUNT_MAX_RECORDS)
        records.RemoveAt(0);
    }
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksDelivered()
  {
    return GetSnapshotBlocks(BlocksDelivered);
  }

  protected static List<Dictionary<string, object>> GetSnapshotBlocks(List<(byte[] hash, List<(string iPPeer, int length)> parts)> blocks)
  {
    lock (blocks)
      return blocks.Select(b => new Dictionary<string, object>
      {
        ["hash"] = b.hash.ToHexString(),
        ["parts"] = b.parts.Select(p => new Dictionary<string, object>
        {
          ["ip"] = p.iPPeer,
          ["length"] = p.length
        }).ToList()
      }).ToList();
  }

  internal List<Dictionary<string, object>> GetSnapshotTXsSent()
  {
    return GetSnapshotSent(TXsSent);
  }

  void RecordTXSent(byte[] hash, string iPPeer)
  {
    lock (LOCK_Peers)
      if (HashesOwn.Contains(hash))
        AddRecord(TXsSent, (hash, [iPPeer]));
  }

  protected static List<Dictionary<string, object>> GetSnapshotSent(List<(byte[] hash, List<string> iPsPeers)> records)
  {
    lock (records)
      return records.Select(r => new Dictionary<string, object>
      {
        ["hash"] = r.hash.ToHexString(),
        ["ips"] = r.iPsPeers.ToList()
      }).ToList();
  }

  void HandleBlockInserted(Block block)
  {
    if (!block.Header.IsParentNewest())
      return;

    lock (LOCK_Peers)
    {
      if (ConfigurationNetwork.IsClient)
      {
        if (!IsBlockMinedOwn(block))
          return;

        HashesOwn.Add(block.Header.Hash);
      }

      foreach (Peer peer in Peers)
        HeadersMessage.SendHeaders(peer, new List<byte[]> { block.Header.Serialize() });
    }
  }

  protected virtual bool IsBlockMinedOwn(Block block)
  {
    return false;
  }

  protected virtual void RemovePeer(Peer peer)
  {
    lock (LOCK_Peers)
      Peers.Remove(peer);
  }

  protected bool IsItemServable(byte[] hash)
  {
    if (!ConfigurationNetwork.IsClient)
      return true;

    lock (LOCK_Peers)
      return HashesOwn.Contains(hash);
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
        iPsCandidate = IPAddresses.Except(Peers.Select(p => p.GetIP())).Except(IPsHandshakeOutbound).ToList();
      }

      if (countPeersOutbound >= ConfigurationNetwork.CountMaxOutboundConnections)
      {
        await Task.Delay(1000 * TIMESPAN_LOOP_PEER_CONNECTOR_SECONDS).ConfigureAwait(false);
        continue;
      }

      if (iPsCandidate.Count == 0)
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

      string iP = iPsCandidate[Random.Shared.Next(iPsCandidate.Count)];

      lock (LOCK_Peers)
        IPsHandshakeOutbound.Add(iP);

      StartPeerOutbound(iP);
    }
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

      lock (LOCK_Peers)
        if (peer == null || !((QueueWaitMessage)peer.MessagesByCommand[QueueWaitMessage.Command]).IsWaitTooLong)
          IPAddresses.Remove(iP);
    }
    finally
    {
      lock (LOCK_Peers)
        IPsHandshakeOutbound.Remove(iP);
    }
  }

  protected abstract Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection);
}