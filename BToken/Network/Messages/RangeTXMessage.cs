namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class RangeTXMessage : NetworkMessage
  {
    internal const string Command = "rangetx";

    const int SIZE_BUFFER_PAYLOAD = 8;
    const int MAX_LEVEL_DOS = 30;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 30;

    internal static readonly (uint Start, uint End) RANGE_WHOLE = (0, uint.MaxValue);


    internal RangeTXMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static bool IsHashInRange(byte[] hash, (uint Start, uint End) range)
    {
      uint position = BitConverter.ToUInt32(hash, 0);

      if (range.Start <= range.End)
        return range.Start <= position && position <= range.End;

      return range.Start <= position || position <= range.End;
    }

    internal static async Task SendRangeTX(Peer peer, (uint Start, uint End) range)
    {
      byte[] payload = [.. BitConverter.GetBytes(range.Start), .. BitConverter.GetBytes(range.End)];

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of rangetx payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      ((PeerBToken)peer).RangeTXReceived = (BitConverter.ToUInt32(Payload, 0), BitConverter.ToUInt32(Payload, 4));
      ((PeerBToken)peer).IDsAccountReceived = null;
    }
  }
}
