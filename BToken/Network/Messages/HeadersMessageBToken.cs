namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class HeadersMessageBToken : HeadersMessage
  {
    internal override async Task Run(Peer peer)
    {
      int startIndex = 0;
      int countHeaders = VarInt.GetInt(Payload, ref startIndex);

      if (countHeaders != 1)
        return;

      ((PeerBToken)peer).HashBlockAnnounced = peer.Network.Blockchain.Parser.ParseHeader(Payload, ref startIndex).Hash;
      ((PeerBToken)peer).TimeBlockAnnounced = DateTime.UtcNow;
    }
  }
}
