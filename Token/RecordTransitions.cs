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

    const int COUNT_MAX_TRANSITIONS = 64;

    long SequenceLast;
    List<(long sequence, string nameToken, string kind, List<byte[]> hashes)> Transitions = new();


    internal void Add(string nameToken, string kind, List<byte[]> hashes)
    {
      Transitions.Add((++SequenceLast, nameToken, kind, hashes));

      if (Transitions.Count > COUNT_MAX_TRANSITIONS)
        Transitions.RemoveAt(0);
    }

    internal List<Dictionary<string, object>> GetSnapshotState(long sequenceSeenLast)
    {
      return Transitions
        .Where(t => t.sequence > sequenceSeenLast)
        .Select(t => new Dictionary<string, object>
        {
          ["sequence"] = t.sequence,
          ["chain"] = t.nameToken,
          ["kind"] = t.kind,
          ["hashes"] = t.hashes.Select(h => h.ToHexString()).ToList()
        })
        .ToList();
    }
  }
}
