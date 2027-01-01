namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class SlotRequestMessage : NetworkMessage
  {
    internal const string Command = "slotrequest";

    const int SIZE_BUFFER_PAYLOAD = Crypto.LENGTH_KEY_PUBLIC_COMPRESSED + Crypto.LENGTH_SIGNATURE_MAX;
    const int MAX_LEVEL_DOS = 3;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;

    static readonly byte[] MARKER_SLOT_REQUEST = [(byte)'S', (byte)'L', (byte)'T'];


    internal SlotRequestMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static byte[] CreateMessageProof(byte[] iDToken, byte[] challenge, byte[] iDAccountService)
    {
      return [.. iDToken, .. MARKER_SLOT_REQUEST, .. challenge, .. iDAccountService];
    }

    internal override async Task Run(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;

      if (peerBToken.Challenge == null)
        throw new ProtocolException($"Received {Command} message without an open challenge.");

      if (LengthDataPayload <= Crypto.LENGTH_KEY_PUBLIC_COMPRESSED)
        throw new ProtocolException($"{Command} message holds no signature.");

      ModuleInbound inbound = ((NetworkBToken)peer.Network).Inbound;

      int index = 0;

      byte[] keyPublic = Payload.ReadBytes(ref index, Crypto.LENGTH_KEY_PUBLIC_COMPRESSED);
      byte[] signature = Payload.ReadBytes(ref index, LengthDataPayload - index);
      byte[] message = CreateMessageProof(peerBToken.BlockchainBToken.IDToken, peerBToken.Challenge, inbound.IDAccountService);

      peerBToken.Challenge = null;

      if (!Crypto.VerifySignature(message, 0, message.Length, keyPublic, signature))
        throw new ProtocolException($"{Command} message contains an invalid signature.");

      await inbound.AdmitCustomer(peerBToken, Crypto.ComputeHash160(keyPublic));
    }
  }
}
