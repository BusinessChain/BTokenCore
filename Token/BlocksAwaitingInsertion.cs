using LiteDB;


namespace BTokenCore;

internal class BlocksAwaitingInsertion
{
  internal const string NAME_FIELD_LOCK_TIME_ANCHOR = "lockTimeAnchor";

  Blockchain Blockchain;
  internal ILiteCollection<BsonDocument> BlocksAwaitingAnchor;


  internal BlocksAwaitingInsertion(Blockchain blockchain)
  {
    Blockchain = blockchain;
  }

  internal static BsonDocument CreateDocumentBlockAwaitingAnchor(Block block)
  {
    return new BsonDocument
    {
      [Blockchain.NAME_FIELD_ID] = block.Header.Hash,
      [Blockchain.NAME_FIELD_HEIGHT] = block.Header.Height,
      [Blockchain.NAME_FIELD_BLOCK_BYTES] = block.Buffer[..block.LengthDataPayload]
    };
  }

  Header ParseHeaderAwaitingAnchor(BsonDocument documentBlock)
  {
    int index = 0;
    Header header = Blockchain.Parser.ParseHeader(documentBlock[Blockchain.NAME_FIELD_BLOCK_BYTES].AsBinary, ref index);
    header.Height = documentBlock[Blockchain.NAME_FIELD_HEIGHT].AsInt32;

    return header;
  }

  internal Block FindBlockAwaitingAnchor(byte[] hash)
  {
    return Blockchain.FindBlockStoredParsed(BlocksAwaitingAnchor, hash, ParseHeaderAwaitingAnchor);
  }

  internal List<Dictionary<string, object>> GetSnapshotState()
  {
    List<(Header header, string kind)> blocks = Blockchain.GetBlocksQueued().Values.Select(b => (b.Header, "queued")).ToList();

    if (BlocksAwaitingAnchor != null)
      foreach (BsonDocument documentBlock in BlocksAwaitingAnchor.FindAll())
        if (!blocks.Any(b => b.header.Hash.IsAllBytesEqual(documentBlock[Blockchain.NAME_FIELD_ID].AsBinary)))
          blocks.Add((ParseHeaderAwaitingAnchor(documentBlock), documentBlock.ContainsKey(NAME_FIELD_LOCK_TIME_ANCHOR) ? "mined" : "rolledBack"));

    return blocks.OrderBy(b => b.header.Height).Select(b =>
    {
      Dictionary<string, object> snapshotBlock = b.header.GetSnapshotState();
      snapshotBlock["kind"] = b.kind;

      return snapshotBlock;
    }).ToList();
  }
}
