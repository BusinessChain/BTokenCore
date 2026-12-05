namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class GetSegmentPartMessage : NetworkMessage
  {
    internal const string Command = "getsegment";

    const int SIZE_BUFFER_PAYLOAD = Crypto.LENGTH_HASH256 + 2 * sizeof(int);

    Dictionary<byte[], int> IndexesEndSegmentServed = new(new EqualityComparerByteArray());


    internal GetSegmentPartMessage()
      : base(SIZE_BUFFER_PAYLOAD, GetDataMessage.MAX_LEVEL_DOS, GetDataMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendGetSegmentPart(Peer peer, byte[] hashBlock, int indexStart)
    {
      byte[] payload = [.. hashBlock, .. BitConverter.GetBytes(indexStart), .. BitConverter.GetBytes(COUNT_BYTES_MAX_PART)];

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal static bool RefundPartSegment(Dictionary<byte[], int> indexesEndSegment, byte[] hashBlock, int indexStart, int indexEnd)
    {
      if (indexStart < indexesEndSegment.GetValueOrDefault(hashBlock))
        return false;

      indexesEndSegment[hashBlock] = indexEnd;
      return true;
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

      BlockchainBToken blockchainBToken = ((PeerBToken)peer).BlockchainBToken;
      SemaphoreSlim semaphoreSegmentsSent = ((NetworkBToken)peer.Network).SemaphoreSegmentsSent;

      await semaphoreSegmentsSent.WaitAsync();

      try
      {
        byte[] segment = peer.Network.ConfigurationNetwork.IsClient
          ? null
          : await blockchainBToken.RunLocked(() => blockchainBToken.GetSegmentSweptByBlock(hashBlock));

        if (segment == null || indexStart < 0 || indexStart >= segment.Length)
        {
          await SendInventories(peer, NotFoundMessage.Command, [new(Inventory.InventoryType.MSG_SEGMENT_SWEEP, hashBlock)]);
          return;
        }

        int countBytes = Math.Min(segment.Length - indexStart, Math.Min(countBytesMax, COUNT_BYTES_MAX_PART));

        if (RefundPartSegment(IndexesEndSegmentServed, hashBlock, indexStart, indexStart + countBytes))
          DOSMonitor.Decrement(1);

        byte[] payload = [
          .. hashBlock,
          .. BitConverter.GetBytes(indexStart),
          .. BitConverter.GetBytes(segment.Length),
          .. segment[indexStart..(indexStart + countBytes)]];

        await peer.SocketCommunication.SendMessage(AccountsMessage.CommandSegment, payload.Length, payload);
      }
      finally
      {
        semaphoreSegmentsSent.Release();
      }
    }
  }
}
