using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal partial class PoolBlocksAwaitingInsertion
  {
    internal List<Dictionary<string, object>> GetSnapshotState()
    {
      List<(Header header, string kind)> blocks = Blockchain.ChainRoot.BlocksQueued.Values.Select(b => (b.Header, "queued")).ToList();

      if (BlocksAwaitingAnchor != null)
        foreach (BsonDocument documentBlock in BlocksAwaitingAnchor.FindAll())
          if (!blocks.Any(b => b.header.Hash.IsAllBytesEqual(documentBlock[NAME_FIELD_ID].AsBinary)))
            blocks.Add((ParseHeaderAwaitingAnchor(documentBlock), documentBlock[NAME_FIELD_KIND].AsString));

      return blocks.OrderBy(b => b.header.Height).Select(b =>
      {
        Dictionary<string, object> snapshotBlock = b.header.GetSnapshotState();
        snapshotBlock["kind"] = b.kind;

        return snapshotBlock;
      }).ToList();
    }
  }
}
