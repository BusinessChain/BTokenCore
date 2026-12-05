namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class BlockMessageBToken : BlockMessage
  {
    HashSet<byte[]> HashesBlocksCompactReceived = new(new EqualityComparerByteArray());

    bool IsSlotWaitAnnounced;


    internal BlockMessageBToken(byte[] bufferReceive)
      : base(bufferReceive)
    { }

    internal void RefundInventoryTokenReceived(Inventory inventory)
    {
      if (HashesBlocksCompactReceived.Add(inventory.Hash))
        DOSMonitorRequests.Decrement(1);
    }

    internal void DelayRequestSegment(PeerBToken peer, int secondsWait)
    {
      if (IsSlotWaitAnnounced)
        throw new ProtocolException($"Received a second {SlotWaitMessage.Command} message for the same segment request.");

      IsSlotWaitAnnounced = true;
      TimeRequest = TimeRequest.AddSeconds(secondsWait);
      peer.TimeSlotSegmentStart = DateTime.MinValue;
    }

    internal void RegisterPartSegmentReceived(PeerBToken peer, int countBytes)
    {
      DOSMonitorRequests.Decrement(1);

      DateTime now = DateTime.UtcNow;
      double secondsPart = (now - TimeRequest).TotalSeconds;

      if (peer.TimeSlotSegmentStart == DateTime.MinValue)
        peer.TimeSlotSegmentStart = now;

      if (IsSlotWaitAnnounced || secondsPart <= 0)
        return;

      peer.RateSegment = countBytes / secondsPart;

      if (countBytes <= COUNT_BYTES_PART_FIRST)
        peer.SecondsRoundTripSegment = secondsPart;
    }

    protected override async Task<bool> TryRequestItemNext(Peer peer)
    {
      if (peer.Connection == Peer.ConnectionType.INBOUND)
        return await base.TryRequestItemNext(peer);

      PeerBToken peerBToken = (PeerBToken)peer;
      BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;

      Inventory inventoryBlocksCompact = await blockchainBToken.RunLocked(() =>
        blockchainBToken.FetchHeaderBlockCompactNext(h => !peer.HashesRefused.Contains(h.Hash)) is Header headerTip
          ? new Inventory(Inventory.InventoryType.MSG_BLOCKS_COMPACT, headerTip.Hash)
          : null);

      if (inventoryBlocksCompact != null)
      {
        NetworkMessage messageResponse = peer.MessagesByCommand[BlocksCompactMessage.Command];
        messageResponse.Payload = new byte[messageResponse.LengthPayloadMax];

        SetInventoryRequested(peerBToken, inventoryBlocksCompact, Peer.StateProtocol.BlocksCompactDownload);

        await SendInventories(peer, GetDataMessage.Command, [inventoryBlocksCompact]);

        return true;
      }

      if (await base.TryRequestItemNext(peer))
        return true;

      double secondsSlotLeft = SECONDS_SLOT_SEGMENT - (DateTime.UtcNow - peerBToken.TimeSlotSegmentStart).TotalSeconds;
      int countBytes = COUNT_BYTES_PART_FIRST;

      if (secondsSlotLeft > 0 && peerBToken.RateSegment > 0)
      {
        countBytes = (int)Math.Min(COUNT_BYTES_MAX_PART, peerBToken.RateSegment * (secondsSlotLeft - peerBToken.SecondsRoundTripSegment));

        if (countBytes < COUNT_BYTES_PART_FIRST)
          return false;
      }

      (Header headerSweep, int indexStart) = await blockchainBToken.RunLocked(() =>
      {
        (Header header, int indexStart) partSlot = peerBToken.HashSegmentSlot == null
          ? (null, 0)
          : blockchainBToken.FetchPartSweepMissingNext(peer.GetIP(), h => h.Hash.IsAllBytesEqual(peerBToken.HashSegmentSlot) && !peer.HashesRefused.Contains(h.Hash));

        return partSlot.header != null
          ? partSlot
          : blockchainBToken.FetchPartSweepMissingNext(peer.GetIP(), h => !peer.HashesRefused.Contains(h.Hash));
      });

      if (headerSweep == null)
        return false;

      if (secondsSlotLeft <= 0 || !headerSweep.Hash.IsAllBytesEqual(peerBToken.HashSegmentSlot))
      {
        countBytes = COUNT_BYTES_PART_FIRST;
        peerBToken.HashSegmentSlot = headerSweep.Hash;
        peerBToken.TimeSlotSegmentStart = DateTime.MinValue;
      }

      SetInventoryRequested(peerBToken, new Inventory(Inventory.InventoryType.MSG_SEGMENT_SWEEP, headerSweep.Hash), Peer.StateProtocol.AccountsDownload);
      peerBToken.IndexSegmentRequested = indexStart;

      await GetSegmentPartMessage.SendGetSegmentPart(peer, headerSweep.Hash, indexStart, countBytes);

      return true;
    }

    void SetInventoryRequested(PeerBToken peer, Inventory inventory, Peer.StateProtocol state)
    {
      peer.InventoryRequested = inventory;

      TimeRequest = DateTime.UtcNow;
      IsSlotWaitAnnounced = false;
      peer.StateCurrent = state;
    }
  }
}
