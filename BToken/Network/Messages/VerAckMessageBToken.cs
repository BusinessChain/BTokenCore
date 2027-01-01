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
        ((NetworkBToken)peer.Network).Inbound.AdmitPeer(peer);

        await peer.SocketCommunication.SendMessage(Command, 0, []);
      }
      else if (!((PriceMessage)peer.MessagesByCommand[PriceMessage.Command]).IsReceived)
        throw new ProtocolException($"Received {Command} message before the price.");

      await base.Run(peer);
    }
  }
}
