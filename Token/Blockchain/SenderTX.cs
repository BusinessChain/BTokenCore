using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal abstract class SenderTX
  {
    protected Blockchain Blockchain;

    protected ILiteCollection<BsonDocument> TXsStored;
    string NameTX;
    int CountBlocksConfirmedStored;

    protected const string NAME_FIELD_TX_RAW = "tXRaw";
    protected const string NAME_FIELD_FEE = "fee";
    protected const string NAME_FIELD_HEIGHT_CONFIRMED = "heightConfirmed";
    protected const string NAME_FIELD_TIME_SENT = "timeSent";
    protected const string NAME_FIELD_HEIGHT_SENT = "heightSent";


    protected SenderTX(Blockchain blockchain, string nameCollection, string nameTX, int countBlocksConfirmedStored)
    {
      Blockchain = blockchain;
      TXsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>(nameCollection);
      NameTX = nameTX;
      CountBlocksConfirmedStored = countBlocksConfirmedStored;

      blockchain.OnBlockInsertedInTransaction += InsertBlock;
      blockchain.OnBlockRolledBackInTransaction += RollBackBlock;
    }

    protected abstract bool TryRemoveTXQueued(TX tX);

    protected virtual void InsertBlock(Block block)
    {
      int height = block.Header.Height;

      HashSet<byte[]> hashesTX = new(block.TXs.Select(t => t.Hash), new EqualityComparerByteArray());

      foreach (BsonDocument documentTX in TXsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0)).ToList())
      {
        TX tX = ParseTXStored(documentTX);
        TX tXInBlock = hashesTX.Contains(tX.Hash) ? tX : block.TXsWallet.Find(tX.IsConflicting);

        if (tXInBlock == null)
          continue;

        if (tXInBlock == tX || TryReplaceTXByVersion(documentTX, tX, tXInBlock))
        {
          documentTX[NAME_FIELD_HEIGHT_CONFIRMED] = height;
          TXsStored.Update(documentTX);

          TryRemoveTXQueued(tX);

          Console.WriteLine($"{NameTX} TX {tXInBlock.Hash.ToHexString()} confirmed at {Blockchain.NameToken} height {height}.");
        }
        else
        {
          DeleteTX(tX);

          Console.WriteLine($"{NameTX} TX {tX.Hash.ToHexString()} evicted by a conflicting TX at {Blockchain.NameToken} height {height}.");
        }
      }

      TXsStored.DeleteMany(Query.Between(NAME_FIELD_HEIGHT_CONFIRMED, 1, height - CountBlocksConfirmedStored));
    }

    protected virtual bool TryReplaceTXByVersion(BsonDocument documentTX, TX tX, TX tXConflicting)
    {
      return false;
    }

    protected virtual void DeleteTX(TX tX)
    {
      TXsStored.Delete(tX.Hash);
      TryRemoveTXQueued(tX);
    }

    protected virtual void RollBackBlock(Block block)
    {
      foreach (BsonDocument documentTX in TXsStored.Find(Query.GTE(NAME_FIELD_HEIGHT_CONFIRMED, block.Header.Height)).ToList())
        UnconfirmTX(documentTX);
    }

    protected virtual void UnconfirmTX(BsonDocument documentTX)
    {
      documentTX[NAME_FIELD_HEIGHT_CONFIRMED] = 0;
      TXsStored.Update(documentTX);
    }

    protected TX ParseTXStored(BsonDocument documentTX)
    {
      byte[] tXRaw = documentTX[NAME_FIELD_TX_RAW].AsBinary;
      int index = 0;

      TX tX = Blockchain.Parser.ParseTX(tXRaw, ref index, isCoinbase: false, verifySignatures: false);

      tX.TXRaw = tXRaw;
      tX.Fee = documentTX[NAME_FIELD_FEE].AsInt64;

      return tX;
    }

    protected BsonDocument CreateDocumentTXStored(TX tX)
    {
      return new BsonDocument
      {
        [NAME_FIELD_ID] = tX.Hash,
        [NAME_FIELD_TX_RAW] = tX.TXRaw,
        [NAME_FIELD_FEE] = tX.Fee,
        [NAME_FIELD_HEIGHT_CONFIRMED] = 0,
        [NAME_FIELD_TIME_SENT] = DateTime.UtcNow.Ticks,
        [NAME_FIELD_HEIGHT_SENT] = Blockchain.GetHeight()
      };
    }

    internal List<TX> LoadTXsUnconfirmed()
    {
      return TXsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0))
        .Select(ParseTXStored)
        .ToList();
    }
  }
}
