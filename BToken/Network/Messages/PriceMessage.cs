namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class PriceMessage : NetworkMessage
  {
    internal const string Command = "price";

    internal const int LENGTH_CHALLENGE = 32;

    const int SIZE_BUFFER_PAYLOAD = Crypto.LENGTH_HASH160 + sizeof(long) + 1 + LENGTH_CHALLENGE + sizeof(long) + sizeof(int);
    const int MAX_LEVEL_DOS = 3;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;

    internal bool IsReceived;


    internal PriceMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendPrice(Peer peer, byte[] iDAccountService, long price, bool isSlotAvailable, byte[] challenge, long priceNext, int heightPriceNext)
    {
      byte[] payload = [
        .. iDAccountService,
        .. BitConverter.GetBytes(price),
        .. BitConverter.GetBytes(isSlotAvailable),
        .. challenge,
        .. BitConverter.GetBytes(priceNext),
        .. BitConverter.GetBytes(heightPriceNext)];

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      if (peer.Connection == Peer.ConnectionType.INBOUND || peer.StateCurrent == Peer.StateProtocol.Handshake && IsReceived)
        throw new ProtocolException($"Received unrequested {Command} message.");

      long price = BitConverter.ToInt64(Payload, Crypto.LENGTH_HASH160);
      long priceNext = BitConverter.ToInt64(Payload, SIZE_BUFFER_PAYLOAD - sizeof(int) - sizeof(long));

      if (price < 0 || priceNext < 0)
        throw new ProtocolException($"Negative price {Math.Min(price, priceNext)} in {Command} message.");

      if (peer.StateCurrent != Peer.StateProtocol.Handshake)
        return;

      IsReceived = true;

      await ((AddressMessage)peer.MessagesByCommand[AddressMessage.Command]).SendGetAddr(peer);
      await peer.SocketCommunication.SendMessage(VerAckMessage.Command, 0, []);
    }
  }
}
