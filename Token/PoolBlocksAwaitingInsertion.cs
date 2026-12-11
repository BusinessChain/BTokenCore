using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal class PoolBlocksAwaitingInsertion
  {
    internal const string NAME_FIELD_LOCK_TIME_ANCHOR = "lockTimeAnchor";
    internal const string NAME_FIELD_KIND = "kind";
    internal const string KIND_MINED = "mined";
    internal const string KIND_ROLLED_BACK = "rolledBack";

    Blockchain Blockchain;
    internal ILiteCollection<BsonDocument> BlocksAwaitingAnchor;


    internal PoolBlocksAwaitingInsertion(Blockchain blockchain)
    {
      Blockchain = blockchain;
    }

    internal static BsonDocument CreateDocumentBlockAwaitingAnchor(Block block, string kind)
    {
      return new BsonDocument
      {
        [NAME_FIELD_ID] = block.Header.Hash,
        [NAME_FIELD_HEIGHT] = block.Header.Height,
        [NAME_FIELD_BLOCK_BYTES] = block.Buffer[..block.LengthDataPayload],
        [NAME_FIELD_KIND] = kind
      };
    }

    Header ParseHeaderAwaitingAnchor(BsonDocument documentBlock)
    {
      int index = 0;
      Header header = Blockchain.Parser.ParseHeader(documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary, ref index);
      header.Height = documentBlock[NAME_FIELD_HEIGHT].AsInt32;

      return header;
    }

    internal Block FindBlockAwaitingAnchor(byte[] hash)
    {
      return Blockchain.FindBlockStoredParsed(BlocksAwaitingAnchor, hash, ParseHeaderAwaitingAnchor);
    }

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
