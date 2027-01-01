namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class VerAckMessageBToken : VerAckMessage
  {
    internal override async Task Run(Peer peer)
    {
      if (peer.StateCurrent != Peer.StateProtocol.Handshake)
        throw new ProtocolException($"Received {Command} message after the handshake.");

      if (peer.Connection == Peer.ConnectionType.INBOUND)
      {
        await ((NetworkBToken)peer.Network).Inbound.AdmitPeer((PeerBToken)peer);
        return;
      }

      if (!((PriceMessage)peer.MessagesByCommand[PriceMessage.Command]).IsReceived)
        throw new ProtocolException($"Received {Command} message before the price.");

      PeerBToken peerBToken = (PeerBToken)peer;

      if (peerBToken.IDAccountService != null)
        await peerBToken.BlockchainBToken.RunLocked(() => ((NetworkBToken)peer.Network).Outbound.ChargeAdmission(peerBToken));

      await base.Run(peer);
    }
  }
}
