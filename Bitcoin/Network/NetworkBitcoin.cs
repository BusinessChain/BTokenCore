using LiteDB;

namespace BTokenCore;

internal partial class NetworkBitcoin : Network
{
  List<TX> TXsQueued = new();

  internal BlockchainBitcoin.AnchorerBitcoin Anchorer;
  internal BlockchainBitcoin.SettlerBitcoin Settler;


  internal NetworkBitcoin(
    LiteDatabase liteDatabase,
    SemaphoreSlim semaphoreBlockchain,
    ICommunication communication)
    : base(
      new BlockchainBitcoin(liteDatabase, semaphoreBlockchain),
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

  internal void SendTX(TX tX)
  {
    lock (LOCK_Peers)
    {
      TXsQueued.Add(tX);
      SendTXsQueued();
    }
  }

  void SendTX(TX tX, Peer peer)
  {
    lock (LOCK_Peers)
    {
      peer.SocketCommunication.SendMessage(TXMessage.Command, tX.TXRaw.Length, tX.TXRaw);
      AddRecord(TXsSent, (tX.Hash, [peer.GetIP()]));
    }
  }

  internal bool TrySendTX(TX tX)
  {
    lock (LOCK_Peers)
    {
      List<Peer> peersAccepting = Peers.Where(p => tX.Fee * 1000 / tX.TXRaw.Length >= (((PeerBitcoin)p).FeeFilter ?? 0)).ToList();

      if (peersAccepting.Count == 0)
        return false;

      foreach (Peer peer in peersAccepting)
        peer.SocketCommunication.SendMessage(TXMessage.Command, tX.TXRaw.Length, tX.TXRaw);

      AddRecord(TXsSent, (tX.Hash, peersAccepting.Select(p => p.GetIP()).ToList()));

      return true;
    }
  }

  internal long? GetFeeFilterMedian()
  {
    lock (LOCK_Peers)
    {
      List<long> feeFilters = Peers.Select(p => ((PeerBitcoin)p).FeeFilter).OfType<long>().Order().ToList();

      return feeFilters.Count == 0 ? null : feeFilters[feeFilters.Count / 2];
    }
  }

  internal void SendTXsQueued()
  {
    lock (LOCK_Peers)
      foreach (TX tX in TXsQueued.ToList())
        if (TrySendTX(tX))
          TXsQueued.Remove(tX);
  }

  internal bool IsTXQueued(byte[] hash)
  {
    lock (LOCK_Peers)
      return TXsQueued.Any(t => t.Hash.IsAllBytesEqual(hash));
  }

  internal bool TryRemoveTXQueued(byte[] hash)
  {
    lock (LOCK_Peers)
      return TXsQueued.RemoveAll(t => t.Hash.IsAllBytesEqual(hash)) > 0;
  }

  protected override Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection)
  {
    return new PeerBitcoin(this, socketCommunication, connection);
  }
}
