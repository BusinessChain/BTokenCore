namespace BTokenCore;

internal partial class NetworkBitcoin : Network
{
  class VerAckMessageBitcoin : VerAckMessage
  {
    internal override async Task Run(Peer peer)
    {
      await base.Run(peer);

      NetworkBitcoin network = (NetworkBitcoin)peer.Network;

      if (network.Anchorer != null)
        foreach (TX anchor in await network.Blockchain.RunLocked(network.Anchorer.LoadAnchorsPending))
          network.SendTX(anchor, peer);

      if (peer.Connection == Peer.ConnectionType.OUTBOUND)
      {
        await ((AddressMessage)peer.MessagesByCommand[AddressMessage.Command]).SendGetAddr(peer);
        await HeadersMessageBitcoin.SendGetHeaders(peer, await peer.Network.Blockchain.RunLocked(peer.Network.Blockchain.GetLocator));
      }
    }
  }
}
