namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class VersionMessageBToken : VersionMessage
  {
    internal override async Task Run(Peer peer)
    {
      VerifyNetworkServices(peer);

      if (peer.Connection == Peer.ConnectionType.OUTBOUND)
        return;

      NetworkBToken network = (NetworkBToken)peer.Network;

      await SendVersion(peer, await network.Blockchain.RunLocked(network.Blockchain.GetHeight));
      await PriceMessage.SendPrice(peer, network.Inbound.Price);

      lock (network.LOCK_Peers)
        if (network.IPAddresses.Count < COUNT_MAX_IP_ADDRESSES)
          network.IPAddresses.Add(peer.GetIP());
    }
  }
}
