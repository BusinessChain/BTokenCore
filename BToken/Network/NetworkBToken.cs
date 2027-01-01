using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  internal BlockchainBToken BlockchainBToken;

  const string ID_INBOUND = "inbound";
  ILiteCollection<BsonDocument> SettingsStored;
  bool IsInboundAllowed;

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

  internal const string NAME_COLLECTION_CREDITS_INBOUND = "creditsInbound";
  ILiteCollection<BsonDocument> CreditsInboundStored;
  ModuleInbound Inbound;

  internal const string NAME_COLLECTION_PROVIDERS_OUTBOUND = "providersOutbound";
  ILiteCollection<BsonDocument> ProvidersOutboundStored;
  ModuleOutbound Outbound;
  Network NetworkParent;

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
    ICommunication communication,
    int port,
    string[] seedAddresses,
    bool isInboundAllowed)
    : base(
      new BlockchainBToken(nameToken, liteDatabase, iDToken, networkParent.Blockchain, semaphoreBlockchain),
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
    NetworkParent = networkParent;
    BlockchainBToken.OnItemsWantedChanged += ReceiveItemsWanted;

    SettingsStored = Node.OpenDatabase("BTokenSettings").GetCollection<BsonDocument>("settingsNetwork");
    CreditsInboundStored = liteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_CREDITS_INBOUND);
    ProvidersOutboundStored = liteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_PROVIDERS_OUTBOUND);
    IsInboundAllowed = isInboundAllowed;

    (bool isEnabled, int countBoxes) = GetSettingsInboundNextStart();

    if (isEnabled)
      Inbound = new ModuleInbound(this, countBoxes);

    Outbound = new ModuleOutbound(this);
  }

  internal override void Start()
  {
    base.Start();

    Inbound?.Start();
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

  internal async Task SetPriceInbound(long price, byte[] iDAccountService)
  {
    if (Inbound == null)
      throw new ProtocolException("Inbound requests are disabled.");

    await BlockchainBToken.RunLocked(() => Inbound.SetPrice(price, iDAccountService));

    List<PeerBToken> peersInbound;

    lock (LOCK_Peers)
      peersInbound = Peers.Where(p => p.Connection == Peer.ConnectionType.INBOUND).Cast<PeerBToken>().ToList();

    foreach (PeerBToken peer in peersInbound)
      Inbound.SendPrice(peer);
  }

  internal async Task StartPaying(long budget, byte[] iDAccount, Wallet wallet)
  {
    await BlockchainBToken.RunLocked(() => Outbound.StartPaying(budget, iDAccount, wallet));
  }

  internal async Task StopPaying()
  {
    await BlockchainBToken.RunLocked(Outbound.StopPaying);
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

  (Header header, int indexStart) FetchItemNext(Inventory.InventoryType type, PeerBToken peer, bool isPeerPreferred, Func<BlockchainBToken.ItemWanted, bool> canPeerDeliver)
  {
    IEnumerable<(Header header, ItemPartial item)> candidates = ItemsWanted
      .Where(i => i.Type == type && canPeerDeliver(i))
      .Select(i => (header: i.Header, item: ItemsPartial.GetValueOrDefault((type, i.Header))))
      .Where(c => c.item == null || c.item.CanPeerFetch(peer, isPeerPreferred));

    (Header header, ItemPartial item) = candidates.FirstOrDefault(c => c.item == null || !c.item.IsAwaited);

    if (header == null)
      (header, item) = candidates.FirstOrDefault(c => c.item.IsHedgeDue());

    if (header == null)
      return (null, 0);

    if (item == null)
      ItemsPartial.Add((type, header), item = new ItemPartial { Header = header });

    item.IsAwaited = true;
    item.TimeAwaited = DateTime.UtcNow;

    return (header, item.Fetch(peer));
  }

  async Task<(bool? isItemValid, List<PeerBToken> peersCulprit)> AddPart(Inventory inventory, int indexStart, int lengthItem, byte[] buffer, int indexBuffer, int countBytes, PeerBToken peer)
  {
    ItemPartial item;
    byte[] bufferItem;

    lock (LOCK_Assembly)
    {
      item = ItemsPartial.FirstOrDefault(i => i.Key.type == inventory.Type && i.Key.header.Hash.IsAllBytesEqual(inventory.Hash)).Value;

      if (item == null || !item.TryAddPart(indexStart, lengthItem, buffer, indexBuffer, countBytes, peer))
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
        IPsPeersProven.UnionWith(item.GetPeers().Select(p => p.GetIP()));

      RecordBlock(inventory.Type, isItemValid.Value, item);

      return (isItemValid, item.Finish(isItemValid.Value));
    }
  }

  void DisconnectPeers(List<PeerBToken> peers)
  {
    lock (LOCK_Peers)
      IPAddresses.ExceptWith(peers.Select(p => p.GetIP()));

    foreach (PeerBToken peer in peers)
      peer.Dispose();
  }

  protected override void RemovePeer(Peer peer)
  {
    base.RemovePeer(peer);

    LeaveDownloadsTX((PeerBToken)peer, DownloadsTX.Keys);

    if (peer.Connection == Peer.ConnectionType.OUTBOUND && peer.StateCurrent != Peer.StateProtocol.Handshake)
    {
      PauseIP(peer.GetIP());
      BlockchainBToken.RunLocked(() => Outbound.HandleDisconnected((PeerBToken)peer));
    }
  }

  protected override async Task<string> ChooseIPOutbound(List<string> iPsCandidate)
  {
    return await BlockchainBToken.RunLocked(() => Outbound.ChooseIP(iPsCandidate));
  }

  protected override async Task HandleOutboundFailed(string iP, Peer peer)
  {
    bool isPriceReceived = peer != null && ((PriceMessage)peer.MessagesByCommand[PriceMessage.Command]).IsReceived;

    if (!isPriceReceived && !Outbound.IsProviderKnown(iP))
      await base.HandleOutboundFailed(iP, peer);
    else if (!isPriceReceived || !((PeerBToken)peer).IsPriceAsked)
      PauseIP(iP);

    await BlockchainBToken.RunLocked(() => Outbound.HandleFailed(iP, (PeerBToken)peer, isPriceReceived));
  }

  async Task PauseIP(string iP)
  {
    lock (LOCK_Peers)
      IPsPaused.Add(iP);

    await Task.Delay(TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS)).ConfigureAwait(false);

    lock (LOCK_Peers)
      IPsPaused.Remove(iP);
  }

  protected override Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection)
  {
    return new PeerBToken(this, socketCommunication, connection);
  }
}
