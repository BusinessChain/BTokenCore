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

    internal async Task AddPartItem(PeerBToken peer, int lengthItem, byte[] buffer, int indexBuffer, int countBytes)
    {
      if (IndexItem == 0)
      {
        BufferItem = [];
        LengthItem = lengthItem;
      }

      if (LengthItem != lengthItem)
        IndexItem = 0;
      else
      {
        BufferItem = BufferItem.WriteGrowing(IndexItem, buffer, indexBuffer, countBytes, LengthItem);
        IndexItem += countBytes;

        if (IndexItem == lengthItem)
        {
          BlockchainBToken blockchainBToken = peer.BlockchainBToken;

          if (InventoryItem.Type == Inventory.InventoryType.MSG_BLOCK)
          {
            Block block = new(BufferItem) { Header = HeaderItem };

            await blockchainBToken.RunLocked(() => blockchainBToken.ReceiveBlock(block));

            TimeDeliveredLast = DateTime.UtcNow;
          }
          else
            await InsertBlocksCompact(blockchainBToken);

          InventoryItem = null;
          BufferItem = null;
          IndexItem = 0;
        }
      }

      await RequestBlockNext(peer);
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
      BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;

      await blockchainBToken.RunLocked(() => FetchItemBlockNext(peerBToken));

      if (InventoryItem != null && await TryRequestPart(peerBToken, InventoryItem, IndexItem))
        return true;

      if (peer.Connection == Peer.ConnectionType.INBOUND
        || SlotSegmentRequested.Inventory != null && GetCountBytesPart(SlotSegmentRequested.Inventory) == 0)
        return false;

      (Header headerSweep, int indexStart) = await blockchainBToken.RunLocked(() =>
      {
        (Header header, int indexStart) partSlot = SlotSegmentRequested.Inventory == null
          ? (null, 0)
          : blockchainBToken.FetchPartSweepMissingNext(peer.GetIP(), h => h.Hash.IsAllBytesEqual(SlotSegmentRequested.Inventory.Hash) && !peer.HashesRefused.Contains(h.Hash));

        return partSlot.header != null
          ? partSlot
          : blockchainBToken.FetchPartSweepMissingNext(peer.GetIP(), h => !peer.HashesRefused.Contains(h.Hash));
      });

      if (headerSweep == null)
        return false;

      return await TryRequestPart(peerBToken, new Inventory(Inventory.InventoryType.MSG_SEGMENT_SWEEP, headerSweep.Hash), indexStart);
    }

    void FetchItemBlockNext(PeerBToken peer)
    {
      BlockchainBToken blockchainBToken = peer.BlockchainBToken;

      Header headerBlocksCompact = peer.Connection == Peer.ConnectionType.OUTBOUND
        ? blockchainBToken.FetchHeaderBlockCompactNext(h => !peer.HashesRefused.Contains(h.Hash))
        : null;

      bool isItemWanted = InventoryItem?.Type == Inventory.InventoryType.MSG_BLOCKS_COMPACT
        ? HeaderItem == headerBlocksCompact
        : InventoryItem != null && peer.CanDeliverBlock(HeaderItem) && blockchainBToken.IsBlockMissing(HeaderItem);

      if (isItemWanted)
        return;

      NetworkBToken network = (NetworkBToken)peer.Network;

      Func<Header, bool> canDeliverBlock = peer.Connection == Peer.ConnectionType.OUTBOUND
        ? peer.CanDeliverBlock
        : h =>
        {
          if (!peer.CanDeliverBlock(h))
            return false;

          lock (network.LOCK_Peers)
            return network.Peers.Count(p => p != peer
              && p.Connection == Peer.ConnectionType.INBOUND
              && ((BlockMessageBToken)p.MessagesByCommand[Command]).HeaderItem == h) < COUNT_MAX_DOWNLOADERS_INBOUND;
        };

      HeaderItem = headerBlocksCompact ?? blockchainBToken.FetchHeaderBlockMissingNext(canDeliverBlock);

      InventoryItem = HeaderItem == null
        ? null
        : new Inventory(headerBlocksCompact != null ? Inventory.InventoryType.MSG_BLOCKS_COMPACT : Inventory.InventoryType.MSG_BLOCK, HeaderItem.Hash);

      BufferItem = null;
      IndexItem = 0;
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
