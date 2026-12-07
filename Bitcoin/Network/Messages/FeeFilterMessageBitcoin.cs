namespace BTokenCore;

internal partial class NetworkBitcoin : Network
{
  class FeeFilterMessageBitcoin : NetworkMessage
  {
    internal const string Command = "feefilter";

    const int SIZE_BUFFER_PAYLOAD = 8;
    const int MAX_LEVEL_DOS = 30;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 30;


    internal FeeFilterMessageBitcoin()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of feefilter payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      ((PeerBitcoin)peer).FeeFilter = BitConverter.ToInt64(Payload, 0);

      if (((NetworkBitcoin)peer.Network).Anchorer is BlockchainBitcoin.AnchorerBitcoin anchorer)
        await peer.Network.Blockchain.RunLocked(anchorer.SendAnchorsUnsent);
    }
  }
}
