namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    const int COUNT_PEERS_PROTECTED_PER_CRITERION = 4;
    const int SECONDS_GRACE_EVICTION = 600;
    const int COUNT_CONNECTIONS_PER_BOX = 250;
    const int COUNT_SLOTS_PER_BOX = 8;
    internal static readonly int SecondsWaitMax = SchedulerSlots.GetSecondsWait(COUNT_CONNECTIONS_PER_BOX - COUNT_SLOTS_PER_BOX, COUNT_SLOTS_PER_BOX);

    NetworkBToken Network;

    internal int CountBoxes;
    int CountMaxConnections;

    List<Peer> PeersHandshakeInbound = new();
    List<ISocketCommunication> QueueInbound = new();

    internal SchedulerSlots SchedulerSegments;
    internal SchedulerSlots SchedulerBlocks;


    internal ModuleInbound(NetworkBToken network, int countBoxes)
    {
      Network = network;
      CountBoxes = countBoxes;
      CountMaxConnections = countBoxes * COUNT_CONNECTIONS_PER_BOX;

      SchedulerSegments = new(countBoxes * COUNT_SLOTS_PER_BOX);
      SchedulerBlocks = new(countBoxes * COUNT_SLOTS_PER_BOX);

      network.BlockchainBToken.OnBlockRolledBack += SchedulerSegments.DropItemsRolledBack;
    }

    internal void Start()
    {
      StartPeerConnectorInbound();
      StartAdmitterInbound();
    }

    async Task StartPeerConnectorInbound()
    {
      Network.Communication.StartListenerCommunicationInbound(Network.ConfigurationNetwork.Port);

      while (true)
      {
        ISocketCommunication socketCommunication = null;

        try
        {
          socketCommunication = await Network.Communication.AcceptSocketCommunicationInbound();

          string iP = socketCommunication.GetIP();

          lock (Network.LOCK_Peers)
          {
            if (Network.Peers.Concat(PeersHandshakeInbound).Any(p => p.GetIP().Equals(iP)))
              throw new ProtocolException("Inbound request rejected.");

            QueueSocketInbound(socketCommunication);
          }

          AdmitSocketInbound(socketCommunication);
        }
        catch
        {
          socketCommunication?.Dispose();
        }
      }
    }

    int CountPeers()
    {
      return Network.Peers.Count(p => p.Connection == Peer.ConnectionType.INBOUND) + PeersHandshakeInbound.Count;
    }

    void QueueSocketInbound(ISocketCommunication socketCommunication)
    {
      string iP = socketCommunication.GetIP();

      int indexQueued = QueueInbound.FindIndex(s => s.GetIP().Equals(iP));

      if (indexQueued < 0)
      {
        if (QueueInbound.Count >= CountMaxConnections)
          throw new ProtocolException("Inbound request rejected.");

        QueueInbound.Add(socketCommunication);
      }
      else
      {
        QueueInbound[indexQueued].Dispose();
        QueueInbound[indexQueued] = socketCommunication;
      }
    }

    void AdmitSocketInbound(ISocketCommunication socketCommunication)
    {
      AdmitPeersInbound();

      int secondsWait;

      lock (Network.LOCK_Peers)
      {
        int indexQueue = QueueInbound.IndexOf(socketCommunication);

        if (indexQueue < 0)
          return;

        secondsWait = GetSecondsWaitQueueInbound(indexQueue);
      }

      QueueWaitMessage.SendQueueWait(socketCommunication, Network.ConfigurationNetwork.MagicBytes, secondsWait);
    }

    async Task StartAdmitterInbound()
    {
      while (!Network.CancellationStop.IsCancellationRequested)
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

        lock (Network.LOCK_Peers)
        {
          if (QueueInbound.Count == 0)
            return;

          if (CountPeers() >= CountMaxConnections)
          {
            List<Peer> peersEvictable = GetPeersInboundUnprotected()
              .Where(p => DateTime.UtcNow - p.TimeConnected >= TimeSpan.FromSeconds(SECONDS_GRACE_EVICTION))
              .ToList();

            if (peersEvictable.Count == 0)
              return;

            Peer peerEvicted = peersEvictable[Random.Shared.Next(peersEvictable.Count)];

            Network.Peers.Remove(peerEvicted);
            peerEvicted.Dispose();
          }

          peer = Network.CreatePeer(QueueInbound[0], Peer.ConnectionType.INBOUND);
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
      List<Peer> peersCandidate = Network.Peers.Where(p => p.Connection == Peer.ConnectionType.INBOUND).ToList();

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
        await peer.Start(await Network.Blockchain.RunLocked(Network.Blockchain.GetHeight));

        lock (Network.LOCK_Peers)
          if (!peer.IsDisposed)
            Network.Peers.Add(peer);
      }
      catch
      {
        peer.Dispose();
      }
      finally
      {
        lock (Network.LOCK_Peers)
          PeersHandshakeInbound.Remove(peer);
      }
    }
  }
}
