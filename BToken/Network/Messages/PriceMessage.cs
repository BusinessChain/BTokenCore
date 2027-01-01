namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class PriceMessage : NetworkMessage
  {
    internal const string Command = "price";

    internal const int LENGTH_CHALLENGE = 32;

    const int SIZE_BUFFER_PAYLOAD = Crypto.LENGTH_HASH160 + sizeof(long) + 1 + LENGTH_CHALLENGE + sizeof(long) + sizeof(int);
    const int SECONDS_WAIT_ADDRESSES = 5;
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

    static async Task HangUp(Peer peer)
    {
      await Task.Delay(TimeSpan.FromSeconds(SECONDS_WAIT_ADDRESSES)).ConfigureAwait(false);

      peer.Dispose();
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      if (peer.Connection == Peer.ConnectionType.INBOUND || peer.StateCurrent == Peer.StateProtocol.Handshake && IsReceived)
        throw new ProtocolException($"Received unrequested {Command} message.");

      int index = 0;

      byte[] iDAccountService = Payload.ReadBytes(ref index, Crypto.LENGTH_HASH160);
      long price = Payload.Read<long>(ref index);
      bool isSlotAvailable = Payload.Read<byte>(ref index) != 0;
      byte[] challenge = Payload.ReadBytes(ref index, LENGTH_CHALLENGE);
      long priceNext = Payload.Read<long>(ref index);
      int heightPriceNext = Payload.Read<int>(ref index);

      if (price < 0 || priceNext < 0)
        throw new ProtocolException($"Negative price {Math.Min(price, priceNext)} in {Command} message.");

      PeerBToken peerBToken = (PeerBToken)peer;

      peerBToken.PriceLast = price;
      peerBToken.PriceNext = priceNext;
      peerBToken.HeightPriceNext = heightPriceNext;

      if (peer.StateCurrent != Peer.StateProtocol.Handshake)
        return;

      IsReceived = true;

      await ((AddressMessage)peer.MessagesByCommand[AddressMessage.Command]).SendGetAddr(peer);

      (bool isSlotRequested, List<byte[]> tXsPayment, byte[] proof) = await peerBToken.BlockchainBToken.RunLocked(() =>
        ((NetworkBToken)peer.Network).Outbound.AnswerPrice(peerBToken, iDAccountService, isSlotAvailable, challenge));

      if (!isSlotRequested)
      {
        if (peerBToken.OfferAsked != null)
          await AccountMessage.SendRequest(peer, ((NetworkBToken)peer.Network).Outbound.IDAccountPaying);

        HangUp(peer);
        return;
      }

      peerBToken.IsPriceAsked = false;

      foreach (byte[] tXPayment in tXsPayment)
        await peer.SocketCommunication.SendMessage(TXMessage.Command, tXPayment.Length, tXPayment);

      if (proof != null)
        await peer.SocketCommunication.SendMessage(SlotRequestMessage.Command, proof.Length, proof);
      else
        await peer.SocketCommunication.SendMessage(VerAckMessage.Command, 0, []);
    }
  }
}
