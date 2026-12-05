namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class BlockMessageBToken : BlockMessage
  {
    Dictionary<byte[], int> IndexesEndSegmentReceived = new(new EqualityComparerByteArray());
    HashSet<byte[]> HashesBlocksCompactReceived = new(new EqualityComparerByteArray());


    internal BlockMessageBToken(byte[] bufferReceive)
      : base(bufferReceive)
    { }

    internal void RefundInventoryTokenReceived(Inventory inventory)
    {
      if (HashesBlocksCompactReceived.Add(inventory.Hash))
        DOSMonitorRequests.Decrement(1);
    }

    internal void RefundPartSegmentReceived(byte[] hashBlock, int indexStart, int indexEnd)
    {
      if (GetSegmentPartMessage.RefundPartSegment(IndexesEndSegmentReceived, hashBlock, indexStart, indexEnd))
        DOSMonitorRequests.Decrement(1);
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

      (Header headerSweep, int indexStart) = await blockchainBToken.RunLocked(() =>
        blockchainBToken.FetchPartSweepMissingNext(peer.GetIP(), h => !peer.HashesRefused.Contains(h.Hash)));

      if (headerSweep == null)
        return false;

      SetInventoryRequested(peerBToken, new Inventory(Inventory.InventoryType.MSG_SEGMENT_SWEEP, headerSweep.Hash), Peer.StateProtocol.AccountsDownload);
      peerBToken.IndexSegmentRequested = indexStart;

      await GetSegmentPartMessage.SendGetSegmentPart(peer, headerSweep.Hash, indexStart);

      return true;
    }

    void SetInventoryRequested(PeerBToken peer, Inventory inventory, Peer.StateProtocol state)
    {
      peer.InventoryRequested = inventory;

      TimeRequest = DateTime.UtcNow;
      peer.StateCurrent = state;
    }
  }
}
