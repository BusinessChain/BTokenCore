namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class PriceMessage : NetworkMessage
  {
    internal const string Command = "price";

    const int SIZE_BUFFER_PAYLOAD = sizeof(long);
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;

    internal bool IsReceived;


    internal PriceMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendPrice(Peer peer, long price)
    {
      byte[] payload = BitConverter.GetBytes(price);

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      if (peer.Connection == Peer.ConnectionType.INBOUND || peer.StateCurrent != Peer.StateProtocol.Handshake)
        throw new ProtocolException($"Received unrequested {Command} message.");

      long price = BitConverter.ToInt64(Payload, 0);

      if (price < 0)
        throw new ProtocolException($"Negative price {price} in {Command} message.");

      IsReceived = true;

      await ((AddressMessage)peer.MessagesByCommand[AddressMessage.Command]).SendGetAddr(peer);
      await peer.SocketCommunication.SendMessage(VerAckMessage.Command, 0, []);
    }
  }
}
