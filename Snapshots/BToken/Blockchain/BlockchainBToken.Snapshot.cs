using LiteDB;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal List<Dictionary<string, object>> GetSnapshotTXPool(int countTXs)
  {
    List<Dictionary<string, object>> snapshotsTX = new();

    foreach (TXBToken tX in TXPool.GetTXsRanked().Take(countTXs))
    {
      Dictionary<string, object> snapshotTX = tX.GetSnapshotState();

      string iPPeerRelaying = TXPool.TXsByHash[tX.Hash].iPPeerRelaying;

      if (iPPeerRelaying != null)
        snapshotTX["ipPeerRelaying"] = iPPeerRelaying;

      snapshotsTX.Add(snapshotTX);
    }

    return snapshotsTX;
  }
}
