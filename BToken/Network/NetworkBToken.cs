using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  BlockchainBToken BlockchainBToken;

  const string ID_CLIENT = "client";
  ILiteCollection<BsonDocument> SettingsStored;

  const int COUNT_SLOTS = 8;
  const int SECONDS_SLOT = 5;
  SchedulerSlots SchedulerSegments = new();
  SchedulerSlots SchedulerBlocks = new();
  int SecondsWaitMax;

  const int COUNT_BYTES_MAX_PART = BlockchainBToken.SIZE_BLOCK_MAX - PartMessage.LENGTH_HEADER;
  const int COUNT_BYTES_PART_FIRST = 16 * 1024;

  const int COUNT_MAX_BLOCKS_COMPACT = 2000;

  const int SECONDS_DELAY_REQUEST_TX_INBOUND = 2;
  const int SECONDS_HEDGE_REQUEST_TX = 3;

  object LOCK_DownloadsTX = new();
  Dictionary<byte[], DownloadTX> DownloadsTX = new(new EqualityComparerByteArray());

  class DownloadTX
  {
    internal List<(PeerBToken Peer, DateTime TimeAnnounced)> Announcers = new();
    internal List<PeerBToken> PeersRequested = new();
    internal DateTime TimeRequestLast;

    internal bool TryRequestFrom(PeerBToken peer)
    {
      if (PeersRequested.Count > 0 && DateTime.UtcNow - TimeRequestLast < TimeSpan.FromSeconds(SECONDS_HEDGE_REQUEST_TX))
        return false;

      List<(PeerBToken Peer, DateTime TimeAnnounced)> candidates = Announcers
        .Where(a => !PeersRequested.Contains(a.Peer) && !a.Peer.IsDisposed)
        .ToList();

      DateTime timeAnnouncedInboundLatest = DateTime.UtcNow.AddSeconds(-SECONDS_DELAY_REQUEST_TX_INBOUND);

      PeerBToken peerCandidate =
        candidates.FirstOrDefault(a => a.Peer.Connection == Peer.ConnectionType.OUTBOUND).Peer
        ?? candidates.FirstOrDefault(a => a.TimeAnnounced <= timeAnnouncedInboundLatest).Peer;

      if (peerCandidate != peer)
        return false;

      PeersRequested.Add(peer);
      TimeRequestLast = DateTime.UtcNow;

      return true;
    }
  }


  internal NetworkBToken(
    BlockchainBToken blockchain,
    ICommunication communication,
    int port,
    string[] seedAddresses)
    : base(
      blockchain,
      communication,
      new Configuration()
      {
        Port = port,
        MagicBytes = [0xB7, 0xD0, 0xC3, 0xE5],
        ProtocolVersion = 1,
        SeedAddresses = seedAddresses,
        NetworkServicesLocal = Configuration.NODE_NETWORK,
        NetworkServicesRemote = Configuration.NODE_NETWORK,
        CountMaxInboundConnections = 250,
        EnableRelay = true
      })
  {
    BlockchainBToken = blockchain;
    BlockchainBToken.OnBlockRolledBack += SchedulerSegments.DropItemsRolledBack;

    SecondsWaitMax = SchedulerSlots.GetSecondsWait(
      ConfigurationNetwork.CountMaxInboundConnections + ConfigurationNetwork.CountMaxOutboundConnections - COUNT_SLOTS);

    SettingsStored = Node.OpenDatabase("BTokenSettings").GetCollection<BsonDocument>("settingsNetwork");
    ConfigurationNetwork.IsClient = GetIsClientStored() ?? OperatingSystem.IsAndroid();
  }

  bool? GetIsClientStored()
  {
    return SettingsStored.FindById(ID_CLIENT)?["isClient"].AsBoolean;
  }

  internal void SetClientNextStart(bool isClient)
  {
    SettingsStored.Upsert(new BsonDocument
    {
      ["_id"] = ID_CLIENT,
      ["isClient"] = isClient
    });
  }

  internal Dictionary<string, object> GetSnapshotClient()
  {
    return new Dictionary<string, object>
    {
      ["isClient"] = ConfigurationNetwork.IsClient,
      ["isClientNextStart"] = GetIsClientStored() ?? ConfigurationNetwork.IsClient,
      ["feePerByteEstimate"] = GetFeePerByteEstimate()
    };
  }

  double? GetFeePerByteEstimate()
  {
    List<double> feesReported;

    lock (LOCK_Peers)
      feesReported = Peers
        .Select(p => ((PeerBToken)p).FeePerByteBlockNextReceived)
        .OfType<double>()
        .Order()
        .ToList();

    if (feesReported.Count == 0)
      return null;

    return (feesReported[(feesReported.Count - 1) / 2] + feesReported[feesReported.Count / 2]) / 2;
  }

  internal override void SendTX(byte[] tXRaw)
  {
    int index = 0;

    TX tX = BlockchainBToken.Parser.ParseTX(tXRaw, ref index, isCoinbase: false, verifySignatures: true);

    if (!BlockchainBToken.IsTXInPool(tX.Hash))
      BlockchainBToken.AddTX(tX, iPPeerRelaying: null);

    lock (LOCK_Peers)
      HashesOwn.Add(tX.Hash);

    QueueTXForRelay(tX);
  }

  protected override bool IsBlockMinedOwn(Block block)
  {
    return block.TXs.Count > 0
      && block.TXs[0].TXOutputs.OfType<TXOutputP2PKH>().Any(o => BlockchainBToken.MinerBToken.Wallet.IsKeyOwned(o.IDAccount));
  }

  void QueueTXForRelay(TX tX)
  {
    List<PeerBToken> peersAnnouncing = new();

    lock (LOCK_DownloadsTX)
      if (DownloadsTX.TryGetValue(tX.Hash, out DownloadTX downloadTX))
        peersAnnouncing.AddRange(downloadTX.Announcers.Select(a => a.Peer));

    lock (LOCK_Peers)
      foreach (PeerBToken peer in Peers)
      {
        HashSet<byte[]> iDsAccountReceived = peer.IDsAccountReceived;

        bool isTXWanted = iDsAccountReceived == null
          ? RangeTXMessage.IsHashInRange(tX.Hash, peer.RangeTXReceived)
          : AccountsMessage.IsTXMatching(tX, iDsAccountReceived);

        if (!isTXWanted || peersAnnouncing.Contains(peer))
          continue;

        lock (peer.HashesTXRequested)
          if (peer.HashesTXRequested.ContainsKey(tX.Hash))
            continue;

        lock (peer.HashesTXQueued)
          peer.HashesTXQueued.Add(tX.Hash);
      }
  }

  void LeaveDownloadsTX(PeerBToken peer, IEnumerable<byte[]> hashesTX)
  {
    lock (LOCK_DownloadsTX)
      foreach (byte[] hashTX in hashesTX.ToList())
        if (DownloadsTX.TryGetValue(hashTX, out DownloadTX downloadTX))
        {
          downloadTX.Announcers.RemoveAll(a => a.Peer == peer);
          downloadTX.PeersRequested.Remove(peer);

          if (downloadTX.Announcers.Count == 0)
            DownloadsTX.Remove(hashTX);
        }
  }

  void DisconnectPeers(List<string> iPs)
  {
    lock (LOCK_Peers)
    {
      IPAddresses.ExceptWith(iPs);

      foreach (Peer peer in Peers.Where(p => iPs.Contains(p.GetIP())).ToList())
        peer.Dispose();
    }
  }

  protected override void RemovePeer(Peer peer)
  {
    base.RemovePeer(peer);

    LeaveDownloadsTX((PeerBToken)peer, DownloadsTX.Keys);
  }

  protected override Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection)
  {
    return new PeerBToken(this, socketCommunication, connection);
  }
}
