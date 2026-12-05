namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class AccountsMessage : NetworkMessage
  {
    internal const string CommandSegment = "segment";

    internal const int LENGTH_HEADER = Crypto.LENGTH_HASH256 + 2 * sizeof(int);
    const int COUNT_MAX_ACCOUNTS = 1_000_000;
    const int LENGTH_MAX_SEGMENT = 9 + COUNT_MAX_ACCOUNTS * BlockchainBToken.Account.LENGTH_ACCOUNT;
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;


    internal AccountsMessage()
      : base(
          LENGTH_HEADER + COUNT_BYTES_MAX_PART,
          MAX_LEVEL_DOS,
          AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal override async Task Run(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;
      Inventory inventoryRequested = peerBToken.InventoryRequested;

      if (peer.StateCurrent != Peer.StateProtocol.AccountsDownload || inventoryRequested.Type != Inventory.InventoryType.MSG_SEGMENT_SWEEP)
        throw new ProtocolException($"Received unrequested {CommandSegment} message.");

      if (LengthDataPayload <= LENGTH_HEADER)
        throw new ProtocolException($"{CommandSegment} message holds no part of a segment.");

      int index = 0;

      byte[] hashBlock = Payload.ReadBytes(ref index, Crypto.LENGTH_HASH256);
      int indexStart = Payload.Read<int>(ref index);
      int lengthSegment = Payload.Read<int>(ref index);
      int countBytes = LengthDataPayload - index;

      if (!hashBlock.IsAllBytesEqual(inventoryRequested.Hash) || indexStart != peerBToken.IndexSegmentRequested)
        throw new ProtocolException($"{CommandSegment} message does not answer the request for index {peerBToken.IndexSegmentRequested} of segment of block {inventoryRequested.Hash.ToHexString()}.");

      if (lengthSegment > LENGTH_MAX_SEGMENT || indexStart + countBytes > lengthSegment)
        throw new ProtocolException($"{CommandSegment} message for block {hashBlock.ToHexString()} has invalid segment length {lengthSegment}.");

      BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;

      if (!await blockchainBToken.RunLocked(() => blockchainBToken.TryAddPartSweep(hashBlock, indexStart, lengthSegment, Payload, index, countBytes, peer.GetIP())))
      {
        NetworkBToken network = (NetworkBToken)peer.Network;

        lock (network.LOCK_Peers)
          network.IPAddresses.Remove(peer.GetIP());

        throw new ProtocolException($"Segment for block {hashBlock.ToHexString()} does not match its HashAccounts.");
      }

      BlockMessageBToken blockMessage = (BlockMessageBToken)peer.MessagesByCommand[BlockMessage.Command];

      blockMessage.RefundPartSegmentReceived(hashBlock, indexStart, indexStart + countBytes);

      DOSMonitor.Decrement(1);

      await blockMessage.RequestBlockNext(peer);
    }
  }
}
