using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  const int COUNT_MAX_BLOCKS_REJECTED = 16;
  List<byte[]> HashesBlockRejected = new();

  const int COUNT_HEADERS_SNAPSHOT_MIN = 10;
  internal const string KIND_ROLLBACK_STARTED = "rollbackStarted";
  internal const string KIND_BLOCK_ROLLED_BACK = "blockRolledBack";
  internal const string KIND_BLOCK_ANCHOR_LOST = "blockAnchorLost";
  internal const string KIND_TXS_RETURNED = "tXsReturned";
  internal const string KIND_ANCHOR_CONFIRMATION_LOST = "anchorConfirmationLost";
  internal const string KIND_ANCHOR_DELETED = "anchorDeleted";
  internal const string KIND_BLOCK_INSERTED = "blockInserted";
  internal const string KIND_ANCHOR_CREATED = "anchorCreated";
  internal const string KIND_ANCHOR_REPLACED = "anchorReplaced";

  internal event Action<string, List<byte[]>> OnTransition;


  internal void AnnounceTransition(string kind, List<byte[]> hashes)
  {
    OnTransition?.Invoke(kind, hashes);
  }

  void RecordBlockRejected(byte[] hash)
  {
    HashesBlockRejected.Add(hash);

    if (HashesBlockRejected.Count > COUNT_MAX_BLOCKS_REJECTED)
      HashesBlockRejected.RemoveAt(0);
  }

  internal virtual Dictionary<string, object> GetSnapshotState(int secondsAgeMax)
  {
    List<Dictionary<string, object>> snapshotsHeader = new();
    long timeNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    for (Header header = ChainRoot.HeaderTipBlockchain; header != null && (snapshotsHeader.Count < COUNT_HEADERS_SNAPSHOT_MIN || timeNow - header.GetUnixTimeSeconds() < secondsAgeMax); header = header.HeaderPrevious)
      snapshotsHeader.Add(header.GetSnapshotState());

    List<Dictionary<string, object>> snapshotsHeaderTree = new();

    ChainRoot.FindInTree<Chain>(chain =>
    {
      for (
        Header header = chain == ChainRoot ? ChainRoot.HeaderTipBlockchain.HeaderNext : chain.HeaderRoot;
        header != null && header.Height <= chain.HeaderTip.Height;
        header = header.HeaderNext)
      {
        Dictionary<string, object> snapshotHeader = header.GetSnapshotState();
        snapshotHeader["queued"] = chain.BlocksQueued.ContainsKey(header.Height);
        snapshotsHeaderTree.Add(snapshotHeader);
      }

      return null;
    });

    return new Dictionary<string, object>
    {
      ["tip"] = new Dictionary<string, object>
      {
        ["hash"] = ChainRoot.HeaderTipBlockchain.Hash.ToHexString(),
        ["height"] = ChainRoot.HeaderTipBlockchain.Height
      },
      ["headers"] = snapshotsHeader,
      ["headersTree"] = snapshotsHeaderTree,
      ["heightBlockStoredOldest"] = GetHeightBlockStoredOldest(),
      ["blocksRejected"] = HashesBlockRejected.Select(h => h.ToHexString()).ToList(),
      ["blocksAwaitingInsertion"] = BlocksAwaitingInsertion.GetSnapshotState()
    };
  }

  internal byte[] GetHashTip()
  {
    return ChainRoot.HeaderTipBlockchain.Hash;
  }
}
