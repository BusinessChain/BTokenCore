using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal abstract partial class Anchorer : SenderTX
  {
    internal Wallet WalletMining;


    protected Anchorer(Blockchain blockchain)
      : base(blockchain, "anchors", "Anchor", BITCOIN_REORG_MARGIN)
    { }

    internal abstract bool TryCreateTXAnchor(TXOutputTokenAnchor tokenAnchor, long feeAnchor, long budget);

    internal abstract long GetCostAnchor(long feeAnchor);

    internal abstract long GetFeeAnchorMin();

    internal abstract long GetStepFeeRaise();

    internal abstract long GetStepFeeDecrease();

    protected abstract bool IsAnchorOwn(TX anchor);

    protected abstract bool IsAnchorMissed(TX anchor);

    protected abstract bool IsAnchorQueued(TX anchor);

    protected override void DeleteTX(TX tX)
    {
      base.DeleteTX(tX);
      Blockchain.AnnounceTransition(KIND_ANCHOR_DELETED, [tX.Hash]);
    }

    protected override void UnconfirmTX(BsonDocument documentTX)
    {
      base.UnconfirmTX(documentTX);
      Blockchain.AnnounceTransition(KIND_ANCHOR_CONFIRMATION_LOST, [documentTX[NAME_FIELD_ID].AsBinary]);
    }

    protected List<TX> LoadAnchorsUnsent()
    {
      return LoadTXsUnconfirmed().Where(IsAnchorQueued).ToList();
    }

    internal void DeleteAnchorsUnsent(List<byte[]> hashesBlockReferenced)
    {
      foreach (TX anchor in LoadAnchorsUnsent())
        if (hashesBlockReferenced.Any(h => h.IsAllBytesEqual(anchor.TXOutputs.OfType<TXOutputTokenAnchor>().Single().HashBlockReferenced)))
          DeleteTX(anchor);
    }

    internal bool IsAnchorUnsentPending()
    {
      return LoadAnchorsUnsent().Any(a => !IsAnchorMissed(a) && IsAnchorOwn(a));
    }

    internal bool IsAnchorUnconfirmed()
    {
      return LoadTXsUnconfirmed().Any(IsAnchorOwn);
    }

    internal int CountAnchorsPending()
    {
      return LoadTXsUnconfirmed().Count(a => !IsAnchorMissed(a) && IsAnchorOwn(a));
    }

    internal int CountAnchorsMissed(DateTime timeSentLatest)
    {
      return TXsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0))
        .Where(d => d[NAME_FIELD_TIME_SENT].AsInt64 <= timeSentLatest.Ticks)
        .Select(ParseTXStored)
        .Count(a => IsAnchorMissed(a) && IsAnchorOwn(a));
    }
  }
}
