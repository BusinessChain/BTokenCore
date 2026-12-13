using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class AnchorerBitcoin : Anchorer
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      List<TXBitcoin> anchorsUnconfirmed = LoadAnchorTXsUnconfirmed().Cast<TXBitcoin>().ToList();

      snapshotState["chipsOutputSpendable"] = CreateSnapshotOutputs(LoadOutputsFree(anchorsUnconfirmed));
      snapshotState["outputsAnchored"] = CreateSnapshotOutputs(anchorsUnconfirmed
        .SelectMany(t => t.Inputs)
        .Select(i => OutputsOwnedStored.FindById(TXOutputOwned.CreateID(i.TXIDOutput, i.IndexOutput)))
        .OfType<TXOutputOwned>());

      return snapshotState;
    }

    static List<Dictionary<string, object>> CreateSnapshotOutputs(IEnumerable<TXOutputOwned> outputs)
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
