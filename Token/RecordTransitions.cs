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

    int CountCallsUpdateTip;
    List<(string nameToken, string kind, List<byte[]> hashes)> TransitionsReorg;
    byte[] HashTipReorgLast;
    List<(string nameToken, string kind, List<byte[]> hashes)> TransitionsReorgLast;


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
          HashTipReorgLast = blockchain.ChainRoot.HeaderTipBlockchain.Hash;
          TransitionsReorgLast = TransitionsReorg;
          TransitionsReorg = null;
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

    internal Dictionary<string, object> GetSnapshotState()
    {
      if (HashTipReorgLast == null)
        return null;

      return new Dictionary<string, object>
      {
        ["hashTip"] = HashTipReorgLast.ToHexString(),
        ["transitions"] = TransitionsReorgLast.Select(t => new Dictionary<string, object>
        {
          ["chain"] = t.nameToken,
          ["kind"] = t.kind,
          ["hashes"] = t.hashes.Select(h => h.ToHexString()).ToList()
        }).ToList()
      };
    }
  }
}
