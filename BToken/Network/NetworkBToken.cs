using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  internal BlockchainBToken BlockchainBToken;

  const string ID_INBOUND = "inbound";
  ILiteCollection<BsonDocument> SettingsStored;
  bool IsInboundAllowed;

  const int COUNT_SLOTS = 8;
  const int SECONDS_SLOT = 5;

  const int COUNT_BYTES_MAX_PART = BlockchainBToken.SIZE_BLOCK_MAX - PartMessage.LENGTH_HEADER;
  const int COUNT_BYTES_PART_FIRST = 16 * 1024;

  const int COUNT_MAX_BLOCKS_COMPACT = 2000;

  const int SECONDS_DELAY_REQUEST_TX_INBOUND = 2;
  const int SECONDS_HEDGE_REQUEST_TX = 3;

  object LOCK_Assembly = new();
  List<BlockchainBToken.ItemWanted> ItemsWanted = new();
  Dictionary<(Inventory.InventoryType type, Header header), ItemPartial> ItemsPartial = new();
  HashSet<string> IPsPeersProven = new();
  List<(byte[] hash, List<(string iPPeer, int length)> parts)> BlocksRejected = new();
  List<(byte[] hash, List<string> iPsPeers)> BlocksServed = new();

  List<ModuleInbound> Inbounds = new();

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
    string nameToken,
    LiteDatabase liteDatabase,
    string iDToken,
    Network networkParent,
    SemaphoreSlim semaphoreBlockchain,
    Blockchain.RecordTransitions transitions,
    ICommunication communication,
    int port,
    string[] seedAddresses,
    bool isInboundAllowed)
    : base(
      new BlockchainBToken(nameToken, liteDatabase, iDToken, networkParent.Blockchain, semaphoreBlockchain, transitions),
      communication,
      new Configuration()
      {
        Port = port,
        MagicBytes = [0xB7, 0xD0, 0xC3, 0xE5],
        ProtocolVersion = 1,
        SeedAddresses = seedAddresses,
        NetworkServicesLocal = Configuration.NODE_NETWORK,
        NetworkServicesRemote = Configuration.NODE_NETWORK,
        EnableRelay = true
      })
  {
    BlockchainBToken = (BlockchainBToken)Blockchain;
    BlockchainBToken.OnItemsWantedChanged += ReceiveItemsWanted;

    SettingsStored = Node.OpenDatabase("BTokenSettings").GetCollection<BsonDocument>("settingsNetwork");
    IsInboundAllowed = isInboundAllowed;
  }

  internal override void Start()
  {
    (bool isEnabled, int countBoxes) = GetSettingsInboundNextStart();

    if (isEnabled)
      for (int i = 0; i < countBoxes; i++)
        Inbounds.Add(new ModuleInbound(this));

    base.Start();

    if (Inbounds.Count > 0)
      StartPeerConnectorInbound();

    foreach (ModuleInbound inbound in Inbounds)
      inbound.StartAdmitterInbound();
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

        ModuleInbound inbound;

        lock (LOCK_Peers)
        {
          if (Peers.Concat(Inbounds.SelectMany(i => i.PeersHandshakeInbound)).Any(p => p.GetIP().Equals(iP)))
            throw new ProtocolException("Inbound request rejected.");

          inbound = Inbounds.Find(i => i.QueueInbound.Any(s => s.GetIP().Equals(iP)))
            ?? Inbounds.MinBy(i => i.CountPeers() + i.QueueInbound.Count);

          inbound.QueueSocketInbound(socketCommunication);
        }

        inbound.AdmitSocketInbound(socketCommunication);
      }
      catch
      {
        socketCommunication?.Dispose();
      }
    }
  }

  internal Dictionary<string, object> GetSnapshotInbound()
  {
    if (Inbounds.Count == 0)
      return null;

    Dictionary<string, object> snapshotInbound = Inbounds[0].GetSnapshotState();
    snapshotInbound["countBoxes"] = Inbounds.Count;

    return snapshotInbound;
  }

  (bool isEnabled, int countBoxes) GetSettingsInboundNextStart()
  {
    BsonDocument settingsInbound = SettingsStored.FindById(ID_INBOUND);

    if (settingsInbound == null)
      return (IsInboundAllowed, 1);

    return (IsInboundAllowed && settingsInbound["isEnabled"].AsBoolean, settingsInbound["countBoxes"].AsInt32);
  }

  internal void SetInboundNextStart(bool isEnabled, int countBoxes)
  {
    if (countBoxes < 1)
      throw new ArgumentException($"The number of inbound boxes {countBoxes} is below 1.", nameof(countBoxes));

    SettingsStored.Upsert(new BsonDocument
    {
      ["_id"] = ID_INBOUND,
      ["isEnabled"] = isEnabled,
      ["countBoxes"] = countBoxes
    });
  }

  internal Dictionary<string, object> GetSnapshotSettingsInbound()
  {
    (bool isEnabledNextStart, int countBoxesNextStart) = GetSettingsInboundNextStart();

    return new Dictionary<string, object>
    {
      ["isInboundAllowed"] = IsInboundAllowed,
      ["isEnabled"] = Inbounds.Count > 0,
      ["isEnabledNextStart"] = isEnabledNextStart,
      ["countBoxes"] = Inbounds.Count,
      ["countBoxesNextStart"] = countBoxesNextStart,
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

  internal void SendTX(byte[] tXRaw)
  {
    int index = 0;

    TX tX = BlockchainBToken.Parser.ParseTX(tXRaw, ref index, isCoinbase: false, verifySignatures: true);

    if (!BlockchainBToken.IsTXInPool(tX.Hash))
      BlockchainBToken.AddTX(tX, iPPeerRelaying: null);

    lock (LOCK_Peers)
      HashesOwn.Add(tX.Hash);

    QueueTXForRelay(tX);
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

  void ReceiveItemsWanted(List<BlockchainBToken.ItemWanted> itemsWanted)
  {
    HashSet<(Inventory.InventoryType type, Header header)> keysWanted = itemsWanted.Select(i => (i.Type, i.Header)).ToHashSet();

    lock (LOCK_Assembly)
    {
      ItemsWanted = itemsWanted;

      foreach ((Inventory.InventoryType type, Header header) key in ItemsPartial.Keys.Where(k => !keysWanted.Contains(k)).ToList())
        ItemsPartial.Remove(key);
    }
  }

  (Header header, int indexStart) FetchItemNext(Inventory.InventoryType type, string iPPeer, bool isPeerPreferred, Func<BlockchainBToken.ItemWanted, bool> canPeerDeliver)
  {
    IEnumerable<(Header header, ItemPartial item)> candidates = ItemsWanted
      .Where(i => i.Type == type && canPeerDeliver(i))
      .Select(i => (header: i.Header, item: ItemsPartial.GetValueOrDefault((type, i.Header))))
      .Where(c => c.item == null || c.item.CanPeerFetch(iPPeer, isPeerPreferred));

    (Header header, ItemPartial item) = candidates.FirstOrDefault(c => c.item == null || !c.item.IsAwaited);

    if (header == null)
      (header, item) = candidates.FirstOrDefault(c => c.item.IsHedgeDue());

    if (header == null)
      return (null, 0);

    if (item == null)
      ItemsPartial.Add((type, header), item = new ItemPartial { Header = header });

    item.IsAwaited = true;
    item.TimeAwaited = DateTime.UtcNow;

    return (header, item.Fetch(iPPeer));
  }

  async Task<(bool? isItemValid, List<string> iPsCulprit)> AddPart(Inventory inventory, int indexStart, int lengthItem, byte[] buffer, int indexBuffer, int countBytes, string iPPeer)
  {
    ItemPartial item;
    byte[] bufferItem;

    lock (LOCK_Assembly)
    {
      item = ItemsPartial.FirstOrDefault(i => i.Key.type == inventory.Type && i.Key.header.Hash.IsAllBytesEqual(inventory.Hash)).Value;

      if (item == null || !item.TryAddPart(indexStart, lengthItem, buffer, indexBuffer, countBytes, iPPeer))
        return (null, []);

      if (inventory.Type == Inventory.InventoryType.MSG_SEGMENT_SWEEP)
        item.IsAwaited = false;

      if (!item.IsComplete())
        return (null, []);

      if (!item.TryStartJudging(out bufferItem))
      {
        RecordBlock(inventory.Type, isItemValid: false, item);
        return (false, item.Finish(isItemValid: false));
      }
    }

    bool? isItemValid = await BlockchainBToken.RunLocked(() => BlockchainBToken.JudgeItem(inventory.Type, item.Header, bufferItem));

    if (isItemValid == null)
      return (null, []);

    lock (LOCK_Assembly)
    {
      if (isItemValid.Value && inventory.Type == Inventory.InventoryType.MSG_SEGMENT_SWEEP)
        IPsPeersProven.UnionWith(item.GetIPsPeers());

      RecordBlock(inventory.Type, isItemValid.Value, item);

      return (isItemValid, item.Finish(isItemValid.Value));
    }
  }

  void RecordBlock(Inventory.InventoryType type, bool isItemValid, ItemPartial item)
  {
    if (type != Inventory.InventoryType.MSG_BLOCK)
      return;

    AddRecord(isItemValid ? BlocksDelivered : BlocksRejected, (item.Header.Hash, item.GetParts()));
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksRejected()
  {
    return GetSnapshotBlocks(BlocksRejected);
  }

  void RecordBlockServed(byte[] hash, string iPPeer)
  {
    lock (BlocksServed)
    {
      (byte[] hash, List<string> iPsPeers) record = BlocksServed.Find(b => b.hash.IsAllBytesEqual(hash));

      if (record.hash == null)
        AddRecord(BlocksServed, (hash, [iPPeer]));
      else
        record.iPsPeers.Add(iPPeer);
    }
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksServed()
  {
    return GetSnapshotSent(BlocksServed);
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
