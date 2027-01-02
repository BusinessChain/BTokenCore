namespace BTokenCore;

internal partial class Network
{
  protected class BlockMessage : NetworkMessage
  {
    internal const string Command = "block";

    internal Block BlockDownload;
    internal DateTime TimeRequest;
    internal DateTime TimeDeliveredLast;

    const int MAX_LEVEL_DOS = 5;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 5;

    protected DOSMonitor DOSMonitorRequests = new(
      GetDataMessage.MAX_LEVEL_DOS,
      GetDataMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES);

    Header HeaderBlockReceivedLast;


    internal BlockMessage(int lengthPayloadMax)
      : base(lengthPayloadMax, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    {
      BlockDownload = new([]);
    }

    internal override async Task Run(Peer peer)
    {
      if (BlockDownload?.Header == null)
        throw new ProtocolException($"Received unrequested block message.");

      BlockDownload.Buffer = Payload;
      BlockDownload.LengthDataPayload = LengthDataPayload;

      await peer.Network.Blockchain.RunLocked(() =>
      {
        if (HeaderBlockReceivedLast?.GetHeaderAncestor(BlockDownload.Header.Height) != BlockDownload.Header)
        {
          HeaderBlockReceivedLast = BlockDownload.Header;
          DOSMonitorRequests.Decrement(1);
        }

        if (peer.Network.Blockchain.ReceiveBlock(BlockDownload))
          AddRecord(peer.Network.BlocksDelivered, (BlockDownload.Header.Hash, [(peer.GetIP(), LengthDataPayload)]));
      });

      TimeDeliveredLast = DateTime.UtcNow;

      DOSMonitor.Decrement(1);

      await RequestBlockNext(peer);
    }

    internal async Task RequestBlockNext(Peer peer)
    {
      if (DOSMonitorRequests.TryIncrement(1))
      {
        if (await TryRequestItemNext(peer))
          return;

        DOSMonitorRequests.Decrement(1);
      }

      BlockDownload.Header = null;
      peer.StateCurrent = Peer.StateProtocol.Idle;
    }

    protected virtual async Task<bool> TryRequestItemNext(Peer peer)
    {
      BlockDownload.Header = await peer.Network.Blockchain.RunLocked(() =>
        peer.Network.Blockchain.FetchHeaderBlockMissingNext(peer.CanDeliverBlock));

      if (BlockDownload.Header == null)
        return false;

      TimeRequest = DateTime.UtcNow;
      peer.StateCurrent = Peer.StateProtocol.BlockDownload;

      await SendInventories(peer, GetDataMessage.Command, [new(Inventory.InventoryType.MSG_BLOCK, BlockDownload.Header.Hash)]);

      return true;
    }
  }
}