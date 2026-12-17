using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal abstract partial class Anchorer
  {
    protected Blockchain Blockchain;
    internal Wallet Wallet;

    protected ILiteCollection<BsonDocument> AnchorsStored;
    protected ILiteCollection<BsonDocument> SettlementsStored;

    const string NAME_FIELD_TX_RAW = "tXRaw";
    const string NAME_FIELD_FEE = "fee";
    const string NAME_FIELD_HEIGHT_CONFIRMED = "heightConfirmed";
    const string NAME_FIELD_TIME_SENT = "timeSent";
    const string NAME_FIELD_HEIGHT_SENT = "heightSent";


    protected Anchorer(Blockchain blockchain, LiteDatabase liteDatabase)
    {
      Blockchain = blockchain;
      Wallet = new Wallet(blockchain.NameToken);

      AnchorsStored = liteDatabase.GetCollection<BsonDocument>("anchors");
      SettlementsStored = liteDatabase.GetCollection<BsonDocument>("settlements");

      blockchain.OnBlockInsertedInTransaction += InsertBlockParent;
      blockchain.OnBlockRolledBackInTransaction += RollBackBlockParent;
    }

    internal abstract bool TryCreateTXAnchor(TXOutputTokenAnchor tokenAnchor, long feeAnchor, long budget);

    internal abstract long GetCostAnchor(long feeAnchor);

    internal abstract long GetFunds();

    internal abstract long GetFeeAnchorMin();

    internal abstract long GetStepFeeRaise();

    internal abstract long GetStepFeeDecrease();

    protected abstract bool IsTXConflicting(TX tX, int height);

    protected abstract bool IsAnchorMissed(TX anchor);

    protected abstract bool IsAnchorQueued(TX anchor);

    protected abstract bool TryRemoveAnchorQueued(TX anchor);

    protected abstract void InsertBlockParentFunds(Block block);

    protected abstract void RollBackBlockParentFunds(Block block);

    void InsertBlockParent(Block block)
    {
      int height = block.Header.Height;

      InsertBlockParentFunds(block);

      HashSet<byte[]> hashesTX = new(block.TXs.Select(t => t.Hash), new EqualityComparerByteArray());

      foreach (ILiteCollection<BsonDocument> tXsStored in new[] { AnchorsStored, SettlementsStored })
      {
        bool isAnchor = tXsStored == AnchorsStored;
        string nameTX = isAnchor ? "Anchor" : "Settlement";

        foreach (BsonDocument documentTX in tXsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0)).ToList())
        {
          TX tX = ParseTXStored(documentTX);

          if (hashesTX.Contains(tX.Hash))
          {
            documentTX[NAME_FIELD_HEIGHT_CONFIRMED] = height;
            tXsStored.Update(documentTX);

            if (isAnchor)
              TryRemoveAnchorQueued(tX);

            Console.WriteLine($"{nameTX} TX {tX.Hash.ToHexString()} confirmed at {Blockchain.NameToken} height {height}.");
          }
          else if (IsTXConflicting(tX, height))
          {
            tXsStored.Delete(documentTX[NAME_FIELD_ID]);

            if (isAnchor)
            {
              TryRemoveAnchorQueued(tX);
              Blockchain.AnnounceTransition(KIND_ANCHOR_DELETED, [tX.Hash]);
            }

            Console.WriteLine($"{nameTX} TX {tX.Hash.ToHexString()} evicted by a conflicting TX at {Blockchain.NameToken} height {height}.");
          }
        }

        tXsStored.DeleteMany(Query.Between(NAME_FIELD_HEIGHT_CONFIRMED, 1, height - BITCOIN_REORG_MARGIN));
      }

      SettlementsStored.DeleteMany(Query.And(
        Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0),
        Query.LTE(NAME_FIELD_HEIGHT_SENT, height - BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES_MAX)));
    }

    void RollBackBlockParent(Block block)
    {
      RollBackBlockParentFunds(block);

      foreach (ILiteCollection<BsonDocument> tXsStored in new[] { AnchorsStored, SettlementsStored })
        foreach (BsonDocument documentTX in tXsStored.Find(Query.GTE(NAME_FIELD_HEIGHT_CONFIRMED, block.Header.Height)).ToList())
        {
          documentTX[NAME_FIELD_HEIGHT_CONFIRMED] = 0;
          tXsStored.Update(documentTX);

          if (tXsStored == AnchorsStored)
            Blockchain.AnnounceTransition(KIND_ANCHOR_CONFIRMATION_LOST, [documentTX[NAME_FIELD_ID].AsBinary]);
        }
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

    protected void InsertTXStored(ILiteCollection<BsonDocument> tXsStored, TX tX)
    {
      tXsStored.Insert(new BsonDocument
      {
        [NAME_FIELD_ID] = tX.Hash,
        [NAME_FIELD_TX_RAW] = tX.TXRaw,
        [NAME_FIELD_FEE] = tX.Fee,
        [NAME_FIELD_HEIGHT_CONFIRMED] = 0,
        [NAME_FIELD_TIME_SENT] = DateTime.UtcNow.Ticks,
        [NAME_FIELD_HEIGHT_SENT] = Blockchain.GetHeight()
      });
    }

    protected List<TX> LoadAnchorsUnsent()
    {
      return LoadAnchorTXsUnconfirmed().Where(IsAnchorQueued).ToList();
    }

    internal void DeleteAnchorsUnsent(List<byte[]> hashesBlockReferenced)
    {
      foreach (TX anchor in LoadAnchorsUnsent())
        if (hashesBlockReferenced.Any(h => h.IsAllBytesEqual(anchor.TXOutputs.OfType<TXOutputTokenAnchor>().Single().HashBlockReferenced)))
        {
          AnchorsStored.Delete(anchor.Hash);
          TryRemoveAnchorQueued(anchor);
          Blockchain.AnnounceTransition(KIND_ANCHOR_DELETED, [anchor.Hash]);
        }
    }

    internal bool IsAnchorUnsentPending()
    {
      return LoadAnchorsUnsent().Any(a => !IsAnchorMissed(a));
    }

    internal bool IsAnchorUnconfirmed()
    {
      return AnchorsStored.Exists(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0));
    }

    protected List<TX> LoadAnchorTXsUnconfirmed()
    {
      return LoadTXsUnconfirmed(AnchorsStored);
    }

    protected List<TX> LoadTXsUnconfirmed(ILiteCollection<BsonDocument> tXsStored)
    {
      return tXsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0))
        .Select(ParseTXStored)
        .ToList();
    }

    internal bool IsPaymentSent(byte[] iDAtomicSwap)
    {
      return LoadTXsUnconfirmed(SettlementsStored)
        .Select(t => t.TXOutputs.OfType<TXOutputSettlement>().Single())
        .Any(s => s.IsPayment && s.IDAtomicSwap.IsAllBytesEqual(iDAtomicSwap));
    }

    internal int CountAnchorsMissed(DateTime timeSentLatest)
    {
      return AnchorsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0))
        .Where(d => d[NAME_FIELD_TIME_SENT].AsInt64 <= timeSentLatest.Ticks)
        .Select(ParseTXStored)
        .Count(IsAnchorMissed);
    }
  }
}
