using System.Net;


namespace BTokenCore;

internal abstract partial class Network
{
  internal Blockchain Blockchain;
  internal Configuration ConfigurationNetwork;

  ICommunication Communication;

  CancellationTokenSource CancellationStop = new();

  const int TIMESPAN_LOOP_PEER_CONNECTOR_SECONDS = 5;
  internal const int TIMEOUT_REQUEST_SECONDS = 60;

  protected object LOCK_Peers = new();
  protected List<Peer> Peers = new();
  List<Peer> PeersHandshakeInbound = new();
  List<ISocketCommunication> QueueInbound = new();
  HashSet<string> IPsHandshakeOutbound = new();
  protected HashSet<byte[]> HashesOwn = new(new EqualityComparerByteArray());

  protected HashSet<string> IPAddresses = new();
  const int COUNT_MAX_IP_ADDRESSES = 10_000;

  const int COUNT_PEERS_PROTECTED_PER_CRITERION = 4;
  const int SECONDS_GRACE_EVICTION = 600;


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

  internal void Start()
  {
    StartPeerConnectorOutbound();

    if (!ConfigurationNetwork.IsClient && ConfigurationNetwork.CountMaxInboundConnections > 0)
    {
      StartPeerConnectorInbound();
      StartAdmitterInbound();
    }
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

  internal abstract void SendTX(byte[] tXRaw);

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

  async Task StartPeerConnectorInbound()
  {
    Communication.StartListenerCommunicationInbound(ConfigurationNetwork.Port);

    while (true)
    {
      ISocketCommunication socketCommunication = null;

      try
      {
        socketCommunication = await Communication.AcceptSocketCommunicationInbound();

        string iP = socketCommunication.GetIP();

        lock (LOCK_Peers)
        {
          if (Peers.Concat(PeersHandshakeInbound).Any(p => p.GetIP().Equals(iP)))
            throw new ProtocolException("Inbound request rejected.");

          int indexQueued = QueueInbound.FindIndex(s => s.GetIP().Equals(iP));

          if (indexQueued < 0)
            QueueInbound.Add(socketCommunication);
          else
          {
            QueueInbound[indexQueued].Dispose();
            QueueInbound[indexQueued] = socketCommunication;
          }
        }

        AdmitPeersInbound();

        int secondsWait;

        lock (LOCK_Peers)
        {
          int indexQueue = QueueInbound.IndexOf(socketCommunication);

          if (indexQueue < 0)
            continue;

          secondsWait = GetSecondsWaitQueueInbound(indexQueue);
        }

        QueueWaitMessage.SendQueueWait(socketCommunication, ConfigurationNetwork.MagicBytes, secondsWait);
      }
      catch
      {
        socketCommunication?.Dispose();
      }
    }
  }

  async Task StartAdmitterInbound()
  {
    while (!CancellationStop.IsCancellationRequested)
    {
      AdmitPeersInbound();

      await Task.Delay(1000).ConfigureAwait(false);
    }
  }

  void AdmitPeersInbound()
  {
    while (true)
    {
      Peer peer;

      lock (LOCK_Peers)
      {
        if (QueueInbound.Count == 0)
          return;

        if (Peers.Count(p => p.Connection == Peer.ConnectionType.INBOUND) + PeersHandshakeInbound.Count >= ConfigurationNetwork.CountMaxInboundConnections)
        {
          List<Peer> peersEvictable = GetPeersInboundUnprotected()
            .Where(p => DateTime.UtcNow - p.TimeConnected >= TimeSpan.FromSeconds(SECONDS_GRACE_EVICTION))
            .ToList();

          if (peersEvictable.Count == 0)
            return;

          Peer peerEvicted = peersEvictable[Random.Shared.Next(peersEvictable.Count)];

          Peers.Remove(peerEvicted);
          peerEvicted.Dispose();
        }

        peer = CreatePeer(QueueInbound[0], Peer.ConnectionType.INBOUND);
        QueueInbound.RemoveAt(0);
        PeersHandshakeInbound.Add(peer);
      }

      StartPeerInbound(peer);
    }
  }

  int GetSecondsWaitQueueInbound(int indexQueue)
  {
    List<DateTime> timesGraceEnd = GetPeersInboundUnprotected()
      .Select(p => p.TimeConnected.AddSeconds(SECONDS_GRACE_EVICTION))
      .Order()
      .ToList();

    if (timesGraceEnd.Count == 0)
      return int.MaxValue;

    DateTime timeAdmission = timesGraceEnd[indexQueue % timesGraceEnd.Count]
      .AddSeconds(indexQueue / timesGraceEnd.Count * SECONDS_GRACE_EVICTION);

    return (int)Math.Ceiling(Math.Max(0, (timeAdmission - DateTime.UtcNow).TotalSeconds));
  }

  List<Peer> GetPeersInboundUnprotected()
  {
    List<Peer> peersCandidate = Peers.Where(p => p.Connection == Peer.ConnectionType.INBOUND).ToList();

    List<Peer> peersBlockDelivered = peersCandidate
      .Where(p => ((BlockMessage)p.MessagesByCommand[BlockMessage.Command]).TimeDeliveredLast > DateTime.MinValue)
      .ToList();

    List<Peer> peersTXDelivered = peersCandidate
      .Where(p => ((TXMessage)p.MessagesByCommand[TXMessage.Command]).TimeDeliveredLast > DateTime.MinValue)
      .ToList();

    HashSet<Peer> peersProtected = peersBlockDelivered
      .OrderByDescending(p => ((BlockMessage)p.MessagesByCommand[BlockMessage.Command]).TimeDeliveredLast)
      .Take(COUNT_PEERS_PROTECTED_PER_CRITERION)
      .Concat(peersTXDelivered
        .OrderByDescending(p => ((TXMessage)p.MessagesByCommand[TXMessage.Command]).TimeDeliveredLast)
        .Take(COUNT_PEERS_PROTECTED_PER_CRITERION))
      .Concat(peersBlockDelivered.Union(peersTXDelivered)
        .OrderBy(p => p.TimeConnected)
        .Take(COUNT_PEERS_PROTECTED_PER_CRITERION))
      .ToHashSet();

    return peersCandidate.Except(peersProtected).ToList();
  }

  async Task StartPeerInbound(Peer peer)
  {
    try
    {
      await peer.Start(await Blockchain.RunLocked(Blockchain.GetHeight));

      lock (LOCK_Peers)
        if (!peer.IsDisposed)
          Peers.Add(peer);
    }
    catch
    {
      peer.Dispose();
    }
    finally
    {
      lock (LOCK_Peers)
        PeersHandshakeInbound.Remove(peer);
    }
  }

  protected abstract Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection);
}