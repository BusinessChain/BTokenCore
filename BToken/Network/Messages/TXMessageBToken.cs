namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class TXMessageBToken : TXMessage
  {
    const int COUNT_MAX_TXS_HANDSHAKE = 25;

    int CountTXsHandshake;


    internal override void IncrementDOSMonitor()
    {
      DOSMonitor.Increment(LengthDataPayload);
    }

    internal override async Task Run(Peer peer)
    {
      BlockchainBToken blockchainBToken = ((PeerBToken)peer).BlockchainBToken;

      int index = 0;

      TX tX = blockchainBToken.Parser.ParseTX(Payload, ref index, isCoinbase: false, verifySignatures: true);

      if (index != LengthDataPayload)
        throw new ProtocolException($"Length {index} of parsed TX not equal to payload length {LengthDataPayload}.");

      Dictionary<byte[], DateTime> hashesTXRequested = ((PeerBToken)peer).HashesTXRequested;

      lock (hashesTXRequested)
        if (!hashesTXRequested.Remove(tX.Hash))
        {
          if (peer.Connection == Peer.ConnectionType.OUTBOUND || peer.StateCurrent != Peer.StateProtocol.Handshake || CountTXsHandshake >= COUNT_MAX_TXS_HANDSHAKE)
            throw new ProtocolException($"Received unrequested {Command} message.");

          CountTXsHandshake += 1;
        }

      try
      {
        await blockchainBToken.RunLocked(() => blockchainBToken.AddTX(tX, peer.GetIP()));

        TimeDeliveredLast = DateTime.UtcNow;

        ((NetworkBToken)peer.Network).QueueTXForRelay(tX);
      }
      catch (ProtocolException)
      { }

      NetworkBToken networkBToken = (NetworkBToken)peer.Network;

      lock (networkBToken.LOCK_DownloadsTX)
        networkBToken.DownloadsTX.Remove(tX.Hash);
    }
  }
}
