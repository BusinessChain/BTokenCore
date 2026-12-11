namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal class RecordTransitions
  {
    internal const string KIND_BLOCK_ROLLED_BACK = "blockRolledBack";
    internal const string KIND_BLOCK_ANCHOR_LOST = "blockAnchorLost";
    internal const string KIND_TXS_RETURNED = "tXsReturned";
    internal const string KIND_ANCHOR_CONFIRMATION_LOST = "anchorConfirmationLost";
    internal const string KIND_ANCHOR_DELETED = "anchorDeleted";
    internal const string KIND_BLOCK_INSERTED = "blockInserted";
    internal const string KIND_ANCHOR_CREATED = "anchorCreated";
    internal const string KIND_ANCHOR_REPLACED = "anchorReplaced";
    internal const string KIND_BLOCK_MINED_PRUNED = "blockMinedPruned";

    const int COUNT_MAX_REORGS = 8;

    int CountCallsUpdateTip;
    List<(string nameToken, string kind, List<byte[]> hashes)> TransitionsReorg;
    List<(byte[] hashTip, List<(string nameToken, string kind, List<byte[]> hashes)> transitions)> Reorgs = new();


    internal void RecordReorg(Blockchain blockchain, Action updateTip)
    {
      CountCallsUpdateTip++;

      try
      {
        updateTip();
      }
      finally
      {
        CountCallsUpdateTip--;

        if (CountCallsUpdateTip == 0 && TransitionsReorg != null)
        {
          Reorgs.Add((blockchain.ChainRoot.HeaderTipBlockchain.Hash, TransitionsReorg));
          TransitionsReorg = null;

          if (Reorgs.Count > COUNT_MAX_REORGS)
            Reorgs.RemoveAt(0);
        }
      }
    }

    internal void StartReorg()
    {
      TransitionsReorg ??= new();
    }

    internal void Add(string nameToken, string kind, List<byte[]> hashes)
    {
      TransitionsReorg?.Add((nameToken, kind, hashes));
    }

    internal List<Dictionary<string, object>> GetSnapshotState()
    {
      return Reorgs.Select(r => new Dictionary<string, object>
      {
        ["hashTip"] = r.hashTip.ToHexString(),
        ["transitions"] = r.transitions.Select(t => new Dictionary<string, object>
        {
          ["chain"] = t.nameToken,
          ["kind"] = t.kind,
          ["hashes"] = t.hashes.Select(h => h.ToHexString()).ToList()
        }).ToList()
      }).ToList();
    }
  }
}
