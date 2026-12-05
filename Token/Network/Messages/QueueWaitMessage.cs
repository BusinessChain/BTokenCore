namespace BTokenCore;

internal partial class Network
{
  protected class QueueWaitMessage : NetworkMessage
  {
    internal const string Command = "queuewait";

    const int SIZE_BUFFER_PAYLOAD = sizeof(int);
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;

    internal bool IsWaitTooLong;


    internal QueueWaitMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendQueueWait(ISocketCommunication socketCommunication, byte[] magicBytes, int secondsWait)
    {
      await socketCommunication.Start(magicBytes);

      byte[] payload = BitConverter.GetBytes(secondsWait);

      await socketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      int secondsWait = BitConverter.ToInt32(Payload, 0);

      if (secondsWait < 0)
        throw new ProtocolException($"Negative wait {secondsWait} in {Command} message.");

      if (peer.Connection == Peer.ConnectionType.INBOUND || peer.StateCurrent != Peer.StateProtocol.Handshake)
        return;

      if (secondsWait > TIMEOUT_REQUEST_SECONDS)
      {
        IsWaitTooLong = true;
        peer.Dispose();
      }
      else
        peer.CancellationHandshake.CancelAfter(TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS + secondsWait));
    }
  }
}
