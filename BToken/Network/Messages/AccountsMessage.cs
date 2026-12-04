namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class AccountsMessage : NetworkMessage
  {
    internal const string CommandSegment = "segment";

    const int COUNT_MAX_ACCOUNTS = 1_000_000;
    const int SIZE_BUFFER_SEGMENT = 9 + COUNT_MAX_ACCOUNTS * BlockchainBToken.Account.LENGTH_ACCOUNT;
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;


    internal AccountsMessage()
      : base(
          SIZE_BUFFER_SEGMENT,
          MAX_LEVEL_DOS,
          AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    {
      Payload = [];
    }

    internal override async Task Run(Peer peer)
    {
      Inventory inventoryRequested = ((PeerBToken)peer).InventoryRequested;

      if (peer.StateCurrent != Peer.StateProtocol.AccountsDownload || inventoryRequested.Type != Inventory.InventoryType.MSG_SEGMENT_SWEEP)
        throw new ProtocolException($"Received unrequested {CommandSegment} message.");

      BlockchainBToken blockchainBToken = ((PeerBToken)peer).BlockchainBToken;

      await blockchainBToken.RunLocked(() => blockchainBToken.AddSegmentDownload(inventoryRequested.Hash, Payload, LengthDataPayload));

      Payload = [];

      BlockMessageBToken blockMessage = (BlockMessageBToken)peer.MessagesByCommand[BlockMessage.Command];

      blockMessage.RefundInventoryTokenReceived(inventoryRequested);

      DOSMonitor.Decrement(1);

      await blockMessage.RequestBlockNext(peer);
    }
  }
}
