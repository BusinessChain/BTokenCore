namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class BlockMessageBToken : BlockMessage
  {
    class SlotRequested
    {
      internal Inventory Inventory;
      internal DateTime TimeStart;
    }

    const int COUNT_MAX_DOWNLOADERS_INBOUND = 8;

    SlotRequested SlotSegmentRequested = new();
    SlotRequested SlotBlockRequested = new();
    double RatePart;
    double SecondsRoundTripPart;

    bool IsSlotWaitAnnounced;

    Inventory InventoryItem;
    Header HeaderItem;
    byte[] BufferItem;
    int LengthItem;
    int IndexItem;


    internal BlockMessageBToken()
      : base(0)
    { }

    internal override Task Run(Peer peer)
    {
      throw new ProtocolException($"Received {Command} message, but BToken peers send blocks only in parts.");
    }

    SlotRequested GetSlotRequested(Inventory.InventoryType type)
    {
      return type == Inventory.InventoryType.MSG_SEGMENT_SWEEP ? SlotSegmentRequested : SlotBlockRequested;
    }

    internal void DelayRequest(PeerBToken peer, int secondsWait)
    {
      if (IsSlotWaitAnnounced)
        throw new ProtocolException($"Received a second {SlotWaitMessage.Command} message for the same {GetPartMessage.Command} request.");

      IsSlotWaitAnnounced = true;
      TimeRequest = TimeRequest.AddSeconds(secondsWait);
      GetSlotRequested(peer.InventoryRequested.Type).TimeStart = DateTime.MinValue;
    }

    internal void RegisterPartReceived(PeerBToken peer, int countBytes)
    {
      DOSMonitorRequests.Decrement(1);

      DateTime now = DateTime.UtcNow;
      double secondsPart = (now - TimeRequest).TotalSeconds;
      SlotRequested slot = GetSlotRequested(peer.InventoryRequested.Type);

      if (slot.TimeStart == DateTime.MinValue)
        slot.TimeStart = now;

      if (IsSlotWaitAnnounced || secondsPart <= 0)
        return;

      RatePart = countBytes / secondsPart;

      if (countBytes <= COUNT_BYTES_PART_FIRST)
        SecondsRoundTripPart = secondsPart;
    }

    internal async Task AddPartBlocksCompact(PeerBToken peer, int lengthItem, byte[] buffer, int indexBuffer, int countBytes)
    {
      if (IndexItem == 0)
      {
        BufferItem = [];
        LengthItem = lengthItem;
      }

      if (LengthItem != lengthItem)
      {
        IndexItem = 0;
        return;
      }

      BufferItem = BufferItem.WriteGrowing(IndexItem, buffer, indexBuffer, countBytes, LengthItem);
      IndexItem += countBytes;

      if (IndexItem < lengthItem)
        return;

      await InsertBlocksCompact(peer.BlockchainBToken);

      InventoryItem = null;
      BufferItem = null;
      IndexItem = 0;
    }

    async Task InsertBlocksCompact(BlockchainBToken blockchainBToken)
    {
      byte[] hashTip = InventoryItem.Hash;
      int index = 0;
      int countBlocksCompact = VarInt.GetInt(BufferItem, ref index);

      if (countBlocksCompact > COUNT_MAX_BLOCKS_COMPACT)
        throw new ProtocolException($"Too many compact blocks {countBlocksCompact} in the batch above block {hashTip.ToHexString()}.");

      List<(Header header, List<TXOutputTokenAnchor> anchors)> blocksCompact = new();

      for (int i = 0; i < countBlocksCompact; i++)
      {
        Header header = blockchainBToken.Parser.ParseHeader(BufferItem, ref index);
        blocksCompact.Add((header, Blockchain.ParserToken.ParseAnchors(BufferItem, ref index)));
      }

      if (index != BufferItem.Length)
        throw new ProtocolException($"The batch above block {hashTip.ToHexString()} has {BufferItem.Length - index} bytes beyond its compact blocks.");

      await blockchainBToken.RunLocked(() => blockchainBToken.InsertBlocksCompact(hashTip, blocksCompact));
    }

    protected override async Task<bool> TryRequestItemNext(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;
      NetworkBToken network = (NetworkBToken)peer.Network;
      string iPPeer = peer.GetIP();

      int indexStartItem;

      lock (network.LOCK_Assembly)
        indexStartItem = FetchItemBlockNext(peerBToken);

      if (InventoryItem != null && await TryRequestPart(peerBToken, InventoryItem, indexStartItem))
        return true;

      if (peer.Connection == Peer.ConnectionType.INBOUND
        || SlotSegmentRequested.Inventory != null && GetCountBytesPart(SlotSegmentRequested.Inventory) == 0)
        return false;

      (Header header, int indexStart) segment = (null, 0);

      lock (network.LOCK_Assembly)
      {
        bool isPeerProven = network.IPsPeersProven.Contains(iPPeer);

        if (SlotSegmentRequested.Inventory != null)
          segment = network.FetchItemNext(Inventory.InventoryType.MSG_SEGMENT_SWEEP, iPPeer, isPeerProven,
            i => i.Header.Hash.IsAllBytesEqual(SlotSegmentRequested.Inventory.Hash) && !peer.HashesRefused.Contains(i.Header.Hash));

        if (segment.header == null)
          segment = network.FetchItemNext(Inventory.InventoryType.MSG_SEGMENT_SWEEP, iPPeer, isPeerProven,
            i => !peer.HashesRefused.Contains(i.Header.Hash));
      }

      if (segment.header == null)
        return false;

      return await TryRequestPart(peerBToken, new Inventory(Inventory.InventoryType.MSG_SEGMENT_SWEEP, segment.header.Hash), segment.indexStart);
    }

    int FetchItemBlockNext(PeerBToken peer)
    {
      NetworkBToken network = (NetworkBToken)peer.Network;
      string iPPeer = peer.GetIP();

      Header headerBlocksCompact = peer.Connection == Peer.ConnectionType.OUTBOUND
        ? network.ItemsWanted.FirstOrDefault(i => i.Type == Inventory.InventoryType.MSG_BLOCKS_COMPACT && !peer.HashesRefused.Contains(i.Header.Hash)).Header
        : null;

      if (InventoryItem?.Type == Inventory.InventoryType.MSG_BLOCKS_COMPACT)
      {
        if (HeaderItem == headerBlocksCompact)
          return IndexItem;
      }
      else if (InventoryItem != null
        && network.ItemsWanted.Any(i => i.Type == Inventory.InventoryType.MSG_BLOCK && i.Header == HeaderItem && peer.CanDeliverBlock(i))
        && network.ItemsPartial.TryGetValue((Inventory.InventoryType.MSG_BLOCK, HeaderItem), out ItemPartial blockPartial)
        && blockPartial.CanPeerFetch(iPPeer, isPeerPreferred: true))
        return blockPartial.Fetch(iPPeer);

      (Header headerBlock, int indexStart) = headerBlocksCompact == null
        ? network.FetchItemNext(Inventory.InventoryType.MSG_BLOCK, iPPeer, isPeerPreferred: true, i =>
        {
          if (!peer.CanDeliverBlock(i))
            return false;

          if (peer.Connection == Peer.ConnectionType.OUTBOUND)
            return true;

          lock (network.LOCK_Peers)
            return network.Peers.Count(p => p != peer
              && p.Connection == Peer.ConnectionType.INBOUND
              && ((BlockMessageBToken)p.MessagesByCommand[Command]).HeaderItem == i.Header) < COUNT_MAX_DOWNLOADERS_INBOUND;
        })
        : (null, 0);

      HeaderItem = headerBlocksCompact ?? headerBlock;

      InventoryItem = HeaderItem == null
        ? null
        : new Inventory(headerBlocksCompact != null ? Inventory.InventoryType.MSG_BLOCKS_COMPACT : Inventory.InventoryType.MSG_BLOCK, HeaderItem.Hash);

      BufferItem = null;
      IndexItem = 0;

      return indexStart;
    }

    int GetCountBytesPart(Inventory inventory)
    {
      SlotRequested slot = GetSlotRequested(inventory.Type);
      double secondsSlotLeft = SECONDS_SLOT - (DateTime.UtcNow - slot.TimeStart).TotalSeconds;

      if (secondsSlotLeft <= 0 || !inventory.IsEqual(slot.Inventory))
      {
        slot.Inventory = inventory;
        slot.TimeStart = DateTime.MinValue;
        return COUNT_BYTES_PART_FIRST;
      }

      if (RatePart <= 0)
        return COUNT_BYTES_PART_FIRST;

      int countBytes = (int)Math.Min(COUNT_BYTES_MAX_PART, RatePart * (secondsSlotLeft - SecondsRoundTripPart));

      return countBytes < COUNT_BYTES_PART_FIRST ? 0 : countBytes;
    }

    async Task<bool> TryRequestPart(PeerBToken peer, Inventory inventory, int indexStart)
    {
      int countBytes = GetCountBytesPart(inventory);

      if (countBytes == 0)
        return false;

      peer.InventoryRequested = inventory;
      peer.IndexPartRequested = indexStart;
      peer.CountBytesPartRequested = countBytes;
      peer.StateCurrent = inventory.Type switch
      {
        Inventory.InventoryType.MSG_BLOCK => Peer.StateProtocol.BlockDownload,
        Inventory.InventoryType.MSG_BLOCKS_COMPACT => Peer.StateProtocol.BlocksCompactDownload,
        _ => Peer.StateProtocol.AccountsDownload
      };

      BlockDownload.Header = inventory.Type == Inventory.InventoryType.MSG_BLOCK ? HeaderItem : null;
      TimeRequest = DateTime.UtcNow;
      IsSlotWaitAnnounced = false;

      await GetPartMessage.SendGetPart(peer, inventory, indexStart, countBytes);

      return true;
    }
  }
}
