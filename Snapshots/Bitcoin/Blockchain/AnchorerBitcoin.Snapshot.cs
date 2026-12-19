namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class AnchorerBitcoin : Anchorer
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["funds"] = GetFunds();
      snapshotState["addressFunding"] = Wallet.AddressAccountReceiving;
      snapshotState["chipsOutputSpendable"] = CreateSnapshotOutputs(Wallet.LoadOutputsFree());
      snapshotState["outputsAnchored"] = CreateSnapshotOutputs(LoadTXsUnconfirmed()
        .SelectMany(t => Wallet.LoadOutputsSpent((TXBitcoin)t))
        .OfType<WalletBitcoin.TXOutputOwned>());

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
          ["hashBlock"] = o.HashBlockCreated.ToHexString()
        })
        .ToList();
    }
  }
}
