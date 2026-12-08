namespace BTokenCore;

internal partial class NetworkBitcoin : Network
{
  internal BlockchainBitcoin.AnchorerBitcoin Anchorer;

  List<(byte[] hash, List<string> iPsPeers)> TXsSent = new();


  internal NetworkBitcoin(
    BlockchainBitcoin blockchain,
    ICommunication communication)
    : base(
      blockchain,
      communication,
      new Configuration()
      {
        Port = 8333,
        MagicBytes = [0xF9, 0xBE, 0xB4, 0xD9],
        ProtocolVersion = 70015,
        NetworkServicesRemote = Configuration.NODE_NETWORK,
        SeedAddresses =
          [
            "seed.bitcoin.sipa.be",
            "dnsseed.bluematt.me",
            "dnsseed.bitcoin.dashjr.org",
            "seed.bitcoinstats.com",
            "seed.bitnodes.io"
          ]
      })
  { }

  internal bool SendTX(TX tX)
  {
    lock (LOCK_Peers)
    {
      List<Peer> peersAccepting = Peers.Where(p => tX.Fee * 1000 / tX.TXRaw.Length >= ((PeerBitcoin)p).FeeFilter).ToList();

      foreach (Peer peer in peersAccepting)
        peer.SocketCommunication.SendMessage(TXMessage.Command, tX.TXRaw.Length, tX.TXRaw);

      if (peersAccepting.Count == 0)
        return false;

      AddRecord(TXsSent, (tX.Hash, peersAccepting.Select(p => p.GetIP()).ToList()));

      return true;
    }
  }

  internal List<Dictionary<string, object>> GetSnapshotTXsSent()
  {
    lock (TXsSent)
      return TXsSent.Select(t => new Dictionary<string, object>
      {
        ["hash"] = t.hash.ToHexString(),
        ["ips"] = t.iPsPeers
      }).ToList();
  }

  protected override Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection)
  {
    return new PeerBitcoin(this, socketCommunication, connection);
  }
}
