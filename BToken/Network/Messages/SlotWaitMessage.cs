namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class SlotWaitMessage : NetworkMessage
  {
    internal const string Command = "slotwait";

    const int SIZE_BUFFER_PAYLOAD = sizeof(int);
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;


    internal SlotWaitMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendSlotWait(Peer peer, int secondsWait)
    {
      byte[] payload = BitConverter.GetBytes(secondsWait);

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      int secondsWait = BitConverter.ToInt32(Payload, 0);

      PeerBToken peerBToken = (PeerBToken)peer;

      if (!peerBToken.IsPartRequested() || secondsWait < 0)
        throw new ProtocolException($"Received unrequested {Command} message.");

      int secondsWaitMax = ((NetworkBToken)peer.Network).SecondsWaitMax;

      if (secondsWait > secondsWaitMax)
        throw new ProtocolException($"{Command} message announces a wait of {secondsWait} seconds, longer than the maximum {secondsWaitMax}.");

      ((BlockMessageBToken)peer.MessagesByCommand[BlockMessage.Command]).DelayRequest(peerBToken, secondsWait);

      DOSMonitor.Decrement(1);
    }
  }
}
