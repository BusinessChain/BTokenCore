namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    const int COUNT_PEERS_PROTECTED_PER_CRITERION = 4;
    const int SECONDS_GRACE_EVICTION = 600;
    const int COUNT_CONNECTIONS_PER_BOX = 250;
    const int COUNT_SLOTS_PER_BOX = 8;
    const int COUNT_MAX_CALLS = 10;
    const int COUNT_CALLS_DRAIN_PER_10_MINUTES = 10;
    internal static readonly int SecondsWaitMax = SchedulerSlots.GetSecondsWait(COUNT_CONNECTIONS_PER_BOX - COUNT_SLOTS_PER_BOX, COUNT_SLOTS_PER_BOX);

    NetworkBToken Network;

    internal int CountBoxes;
    int CountMaxConnections;
    internal long Price;

    List<Peer> PeersHandshakeInbound = new();
    Dictionary<string, DOSMonitor> MonitorsCallsByIP = new();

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

    internal async Task Start()
    {
      Network.Communication.StartListenerCommunicationInbound(Network.ConfigurationNetwork.Port);

      while (true)
      {
        ISocketCommunication socketCommunication = null;

        try
        {
          socketCommunication = await Network.Communication.AcceptSocketCommunicationInbound();

          string iP = socketCommunication.GetIP();
          Peer peer;

          lock (Network.LOCK_Peers)
          {
            if (!TryCountCall(iP)
              || PeersHandshakeInbound.Count >= CountMaxConnections
              || Network.Peers.Concat(PeersHandshakeInbound).Any(p => p.GetIP().Equals(iP)))
              throw new ProtocolException("Inbound request rejected.");

            peer = Network.CreatePeer(socketCommunication, Peer.ConnectionType.INBOUND);
            PeersHandshakeInbound.Add(peer);
          }

          StartPeerInbound(peer);
        }
        catch
        {
          socketCommunication?.Dispose();
        }
      }
    }

    bool TryCountCall(string iP)
    {
      foreach (string iPDrained in MonitorsCallsByIP.Where(m => m.Value.IsDrained()).Select(m => m.Key).ToList())
        MonitorsCallsByIP.Remove(iPDrained);

      if (!MonitorsCallsByIP.TryGetValue(iP, out DOSMonitor monitorCalls))
        MonitorsCallsByIP.Add(iP, monitorCalls = new(COUNT_MAX_CALLS, COUNT_CALLS_DRAIN_PER_10_MINUTES));

      return monitorCalls.TryIncrement(1);
    }

    internal void AdmitPeer(Peer peer)
    {
      lock (Network.LOCK_Peers)
      {
        if (Network.Peers.Count(p => p.Connection == Peer.ConnectionType.INBOUND) >= CountMaxConnections)
        {
          List<Peer> peersEvictable = GetPeersInboundUnprotected()
            .Where(p => DateTime.UtcNow - p.TimeConnected >= TimeSpan.FromSeconds(SECONDS_GRACE_EVICTION))
            .ToList();

          if (peersEvictable.Count == 0)
            throw new ProtocolException("No inbound slot can be had.");

          Peer peerEvicted = peersEvictable[Random.Shared.Next(peersEvictable.Count)];

          Network.Peers.Remove(peerEvicted);
          peerEvicted.Dispose();
        }

        peer.TimeConnected = DateTime.UtcNow;

        PeersHandshakeInbound.Remove(peer);
        Network.Peers.Add(peer);
      }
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
