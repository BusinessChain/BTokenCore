namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class AnchorerBitcoin : Anchorer
  {
    internal override Dictionary<string, object> GetSnapshotState(HashSet<byte[]> iDsAccount)
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState(iDsAccount);

      snapshotState["funds"] = GetFunds(iDsAccount);
      snapshotState["addressFunding"] = null;
      snapshotState["isTracked"] = iDsAccount.All(Wallet.IsAccountTracked);
      snapshotState["chipsOutputSpendable"] = CreateSnapshotOutputs(Wallet.LoadOutputsFree(iDsAccount.Contains));
      snapshotState["outputsAnchored"] = CreateSnapshotOutputs(LoadTXsUnconfirmed()
        .SelectMany(t => Wallet.LoadOutputsSpent((TXBitcoin)t))
        .OfType<WalletBitcoin.TXOutputOwned>()
        .Where(o => iDsAccount.Contains(o.IDAccount)));

      return snapshotState;
    }

    static List<Dictionary<string, object>> CreateSnapshotOutputs(IEnumerable<WalletBitcoin.TXOutputOwned> outputs)
    {
      return outputs
        .Select(o => new Dictionary<string, object>
        {
          ["hashTX"] = o.TXID.ToHexString(),
          ["index"] = o.Index,
          ["value"] = o.Value,
          ["address"] = o.IDAccount.BinaryToBase58Check(),
          ["hashBlock"] = o.HashBlockCreated.ToHexString()
        })
        .ToList();
    }
  }
}
