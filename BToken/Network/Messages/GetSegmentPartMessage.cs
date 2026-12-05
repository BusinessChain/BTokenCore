namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class GetSegmentPartMessage : NetworkMessage
  {
    internal const string Command = "getsegment";

    const int SIZE_BUFFER_PAYLOAD = Crypto.LENGTH_HASH256 + 2 * sizeof(int);


    internal GetSegmentPartMessage()
      : base(SIZE_BUFFER_PAYLOAD, GetDataMessage.MAX_LEVEL_DOS, GetDataMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendGetSegmentPart(Peer peer, byte[] hashBlock, int indexStart, int countBytesMax)
    {
      byte[] payload = [.. hashBlock, .. BitConverter.GetBytes(indexStart), .. BitConverter.GetBytes(countBytesMax)];

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      int index = 0;

      byte[] hashBlock = Payload.ReadBytes(ref index, Crypto.LENGTH_HASH256);
      int indexStart = Payload.Read<int>(ref index);
      int countBytesMax = Payload.Read<int>(ref index);

      if (countBytesMax <= 0)
        throw new ProtocolException($"{Command} message requests {countBytesMax} bytes.");

      NetworkBToken network = (NetworkBToken)peer.Network;
      BlockchainBToken blockchainBToken = network.BlockchainBToken;
      Inventory inventory = new(Inventory.InventoryType.MSG_SEGMENT_SWEEP, hashBlock);

      if (network.ConfigurationNetwork.IsClient)
      {
        DOSMonitor.Decrement(1);
        await SendInventories(peer, NotFoundMessage.Command, [inventory]);
        return;
      }

      SlotSegment slot = network.TakeSlotSegment((PeerBToken)peer, hashBlock, out int secondsWait);
      bool isQueued = secondsWait > 0;

      if (!isQueued)
        DOSMonitor.Decrement(1);

      try
      {
        if (isQueued)
        {
          using CancellationTokenRegistration registration = peer.CancellationDisposed.Token.Register(() => network.ReleaseSlotSegment(slot));

          await SlotWaitMessage.SendSlotWait(peer, secondsWait);
          await slot.Granted.Task;
        }

        peer.CancellationDisposed.Token.ThrowIfCancellationRequested();

        byte[] segment = slot.Segment ?? await blockchainBToken.RunLocked(() => slot.Segment = blockchainBToken.GetSegmentSweptByBlock(hashBlock));

        if (segment == null || indexStart < 0 || indexStart >= segment.Length)
        {
          network.ReleaseSlotSegment(slot);
          await SendInventories(peer, NotFoundMessage.Command, [inventory]);
          return;
        }

        int countBytes = Math.Min(segment.Length - indexStart, Math.Min(countBytesMax, COUNT_BYTES_MAX_PART));

        byte[] payload = [
          .. hashBlock,
          .. BitConverter.GetBytes(indexStart),
          .. BitConverter.GetBytes(segment.Length),
          .. segment[indexStart..(indexStart + countBytes)]];

        await network.SendPartSegment(slot, payload);
      }
      catch
      {
        network.ReleaseSlotSegment(slot);
        throw;
      }

      if (isQueued)
        DOSMonitor.Decrement(1);
    }
  }
}
