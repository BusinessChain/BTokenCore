namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class TXMessageBToken : TXMessage
  {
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
          throw new ProtocolException($"Received unrequested {Command} message.");

      try
      {
        await blockchainBToken.RunLocked(() => blockchainBToken.AddTX(tX, peer.GetIP()));

        TimeDeliveredLast = DateTime.UtcNow;

        if (!peer.Network.ConfigurationNetwork.IsClient)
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
