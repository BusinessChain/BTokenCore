using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class DatabaseAtomicSwaps
  {
    internal const string NAME_COLLECTION = "atomicSwaps";

    BlockchainBToken Blockchain;
    ILiteCollection<AtomicSwap> AtomicSwaps;

    record struct Reservation(AtomicSwap AtomicSwap, byte[] IDAccountReceive, int HeightBitcoinReservation, int HeightBlockExpired, int HeightDeadline, int HeightBitcoinDeadline, int? HeightBitcoinPayment);


    internal DatabaseAtomicSwaps(BlockchainBToken blockchain)
    {
      Blockchain = blockchain;
    }

    internal void Open(LiteDatabase liteDatabase)
    {
      AtomicSwaps = liteDatabase.GetCollection<AtomicSwap>(NAME_COLLECTION);
      AtomicSwaps.EnsureIndex(nameof(AtomicSwap.HeightCreated));
      AtomicSwaps.EnsureIndex(nameof(AtomicSwap.HeightBitcoinOpenLast));
    }

    internal void Insert(TXOutputAtomicSwap tXOutputAtomicSwap, byte[] iDAccountRefund, Header header)
    {
      AtomicSwaps.Upsert(new AtomicSwap
      {
        ID = tXOutputAtomicSwap.ID,
        Value = tXOutputAtomicSwap.IDCustomToken == null ? tXOutputAtomicSwap.Value : tXOutputAtomicSwap.Amount,
        AmountBitcoin = tXOutputAtomicSwap.AmountBitcoin,
        IDAccountRefund = iDAccountRefund,
        HeightCreated = header.Height,
        HeightBitcoinOpenLast = (header.HeaderParent?.Height ?? 0) + tXOutputAtomicSwap.CountBlocksRefund,
        IDCustomToken = tXOutputAtomicSwap.IDCustomToken
      });
    }

    internal void DeleteCustomTokens(List<TXOutputCustomTokenDeletion> tXOutputsDeletion, int height)
    {
      List<AtomicSwap> atomicSwaps = tXOutputsDeletion
        .Select(o => (o.IDCustomToken, atomicSwap: AtomicSwaps.FindById(o.IDAccountOrAtomicSwap)))
        .Where(d => d.atomicSwap != null && d.IDCustomToken.IsAllBytesEqual(d.atomicSwap.IDCustomToken))
        .Select(d => d.atomicSwap)
        .ToList();

      foreach (AtomicSwap atomicSwap in SelectUnfinished(atomicSwaps, height))
        SetHeightDeleted(atomicSwap, height);
    }

    internal decimal SumUnfinished(byte[] iDCustomToken, byte[] iDAccountIssuing, int height)
    {
      List<AtomicSwap> atomicSwaps = AtomicSwaps.Find(Query.GTE(nameof(AtomicSwap.HeightCreated), height - TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX))
        .Where(s => iDCustomToken.IsAllBytesEqual(s.IDCustomToken) && !s.IDAccountRefund.IsAllBytesEqual(iDAccountIssuing))
        .ToList();

      return SelectUnfinished(atomicSwaps, height).Sum(s => (decimal)s.Value);
    }

    List<AtomicSwap> SelectUnfinished(List<AtomicSwap> atomicSwaps, int height)
    {
      if (atomicSwaps.Count == 0)
        return atomicSwaps;

      (SortedDictionary<byte[], Reservation> reservations, _, int heightBitcoinLast) = WalkSettlements(height, TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX, GetHeadersBitcoinCovered);

      return atomicSwaps.Where(s => !IsFinished(s, reservations.GetValueOrDefault(s.ID), height + 1, heightBitcoinLast + 1)).ToList();
    }

    internal string GetReasonPaymentCancelled(byte[] iD, byte[] iDAccountReceive)
    {
      if (!Blockchain.Synchronizer.IsAccountsAtTip() || GetHeightBitcoinDeadline(iD, iDAccountReceive) != null)
        return null;

      return AtomicSwaps.FindById(iD)?.HeightDeleted > 0
        ? BlockchainBitcoin.SettlerBitcoin.REASON_CANCELLED_DELETED
        : BlockchainBitcoin.SettlerBitcoin.REASON_CANCELLED_UNRESERVED;
    }

    internal int? GetHeightBitcoinDeadline(byte[] iD, byte[] iDAccountReceive)
    {
      return LoadAtomicSwaps()?.Find(s => s.atomicSwap.ID.IsAllBytesEqual(iD)).reservation is (byte[] iDAccountReserved, _, _, int heightBitcoinDeadline)
        && iDAccountReserved.IsAllBytesEqual(iDAccountReceive)
          ? heightBitcoinDeadline
          : null;
    }

    void SetHeightDeleted(AtomicSwap atomicSwap, int heightDeleted)
    {
      atomicSwap.HeightDeleted = heightDeleted;
      AtomicSwaps.Update(atomicSwap);
    }

    static bool IsFinished(AtomicSwap atomicSwap, Reservation reservation, int height, int heightBitcoinFirst)
    {
      return reservation.HeightBitcoinPayment < heightBitcoinFirst
        || GetHeightBitcoinEnd(atomicSwap, reservation) < heightBitcoinFirst
        || atomicSwap.HeightDeleted > 0 && atomicSwap.HeightDeleted < height;
    }

    static int GetHeightBitcoinEnd(AtomicSwap atomicSwap, Reservation reservation)
    {
      return Math.Max(atomicSwap.HeightBitcoinOpenLast, reservation.HeightBitcoinDeadline);
    }

    internal void Prune(int heightPrune)
    {
      AtomicSwaps.DeleteMany(Query.LT(nameof(AtomicSwap.HeightCreated), heightPrune - TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX));
    }

    internal void RollBack(int height)
    {
      AtomicSwaps.DeleteMany(Query.EQ(nameof(AtomicSwap.HeightCreated), height));

      foreach (AtomicSwap atomicSwap in AtomicSwaps.Find(Query.GTE(nameof(AtomicSwap.HeightCreated), height - TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX)).Where(s => s.HeightDeleted == height).ToList())
        SetHeightDeleted(atomicSwap, 0);
    }

    internal List<(byte[] iDAccount, byte[] iDCustomToken, long value, bool isRelease)> ComputeCredits(int height)
    {
      (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) = WalkSettlements(height, TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX, GetHeadersBitcoinCovered);

      IEnumerable<AtomicSwap> atomicSwapsUnpaid = AtomicSwaps.Find(Query.Between(nameof(AtomicSwap.HeightBitcoinOpenLast), heightBitcoinFirst, heightBitcoinLast))
        .Where(s => !reservations.ContainsKey(s.ID))
        .Select(s => new Reservation(s, null, 0, 0, 0, 0, null))
        .Concat(reservations.Values.Where(r => r.HeightBitcoinPayment == null))
        .Where(r => GetHeightBitcoinEnd(r.AtomicSwap, r) >= heightBitcoinFirst && GetHeightBitcoinEnd(r.AtomicSwap, r) <= heightBitcoinLast)
        .Select(r => r.AtomicSwap);

      return reservations.Values
        .Where(r => r.HeightBitcoinPayment >= heightBitcoinFirst)
        .Select(r => (iDAccount: r.IDAccountReceive, atomicSwap: r.AtomicSwap, isRelease: true))
        .Concat(atomicSwapsUnpaid.Select(s => (iDAccount: s.IDAccountRefund, atomicSwap: s, isRelease: false)))
        .Where(c => c.atomicSwap.HeightDeleted == 0)
        .OrderBy(c => c.atomicSwap.IDCustomToken != null)
        .Select(c => (c.iDAccount, c.atomicSwap.IDCustomToken, c.atomicSwap.Value, c.isRelease))
        .ToList();
    }

    internal List<(AtomicSwap atomicSwap, (byte[] iDAccountReceive, int heightBitcoinReservation, int depthSecured, int heightBitcoinDeadline)? reservation, (byte[] iDAccountReceive, int heightBitcoinPayment)? payment, int heightBitcoinEnd, bool isFinished)> LoadAtomicSwaps()
    {
      const int COUNT_BLOCKS_WALK = TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX + TXOutputAtomicSwap.COUNT_BLOCKS_LISTED_FINISHED;

      if (!Blockchain.Synchronizer.IsAccountsAtTip())
        return null;

      Header headerTip = Blockchain.ChainRoot.HeaderTipBlockchain;
      int height = headerTip.Height + 2;
      List<Header> headersBitcoinUnanchored = new();

      for (Header headerBitcoin = headerTip.HeaderParent.HeaderNext; headerBitcoin != null && headerBitcoin.Height <= Blockchain.BlockchainParent.GetHeight(); headerBitcoin = headerBitcoin.HeaderNext)
        headersBitcoinUnanchored.Add(headerBitcoin);

      Func<int, List<Header>> getHeadersBitcoin = h => h == height ? headersBitcoinUnanchored : GetHeadersBitcoinCovered(h);

      (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) = WalkSettlements(height, COUNT_BLOCKS_WALK, getHeadersBitcoin);

      int heightEarlier = Math.Max(height - TXOutputAtomicSwap.COUNT_BLOCKS_LISTED_FINISHED, 1);
      int heightBitcoinFirstEarlier = getHeadersBitcoin(heightEarlier).FirstOrDefault()?.Height ?? 0;

      return AtomicSwaps.Find(Query.GTE(nameof(AtomicSwap.HeightCreated), height - COUNT_BLOCKS_WALK))
        .Select(s => (atomicSwap: s, reservation: reservations.GetValueOrDefault(s.ID)))
        .Where(e => !IsFinished(e.atomicSwap, e.reservation, heightEarlier, heightBitcoinFirstEarlier))
        .OrderBy(e => e.atomicSwap.ID, DatabaseAccounts.ComparerID)
        .Select(e => (
          e.atomicSwap,
          e.atomicSwap.HeightDeleted == 0 && e.reservation.HeightBitcoinPayment == null && e.reservation.HeightBitcoinDeadline > heightBitcoinLast
            ? (e.reservation.IDAccountReceive, e.reservation.HeightBitcoinReservation, GetDepth(e.reservation), heightBitcoinLast + GetCountBlocksLeft(e.reservation))
            : ((byte[], int, int, int)?)null,
          e.reservation.HeightBitcoinPayment is int heightBitcoinPayment
            ? (e.reservation.IDAccountReceive, heightBitcoinPayment)
            : ((byte[], int)?)null,
          e.reservation.HeightBitcoinPayment ?? GetHeightBitcoinEnd(e.atomicSwap, e.reservation),
          IsFinished(e.atomicSwap, e.reservation, height, heightBitcoinFirst)))
        .ToList();
    }

    int GetCountBlocksLeft(Reservation reservation)
    {
      int heightCreated = reservation.AtomicSwap.HeightCreated;
      Header headerCreated = Blockchain.ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(heightCreated);
      int countBlocksAnchoredMax = 0;

      Blockchain.ChainRoot.FindInTree<Chain>(chain =>
      {
        if (chain.HeaderTip.GetHeaderAncestor(heightCreated) == headerCreated)
          countBlocksAnchoredMax = Math.Max(countBlocksAnchoredMax, chain.HeaderTip.Height + 1 - GetHeightBlockFirst(chain.HeaderTip, reservation));

        return null;
      });

      return Math.Max(0, TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES + 1 - countBlocksAnchoredMax);
    }

    int GetDepth(Reservation reservation)
    {
      Header headerTip = Blockchain.ChainRoot.HeaderTipBlockchain;
      int heightBlockSecured = Math.Max(reservation.AtomicSwap.HeightCreated, reservation.HeightBlockExpired);

      if (reservation.AtomicSwap.IDCustomToken != null)
        heightBlockSecured = Math.Max(heightBlockSecured, Blockchain.Accounts.LoadAccountSwept(reservation.IDAccountReceive)?.HeightAccountCreated ?? headerTip.Height);

      Header headerBlockSecured = headerTip.GetHeaderAncestor(heightBlockSecured);
      int heightMax = heightBlockSecured;

      Blockchain.ChainRoot.FindInTree<Chain>(chain =>
      {
        if (chain.HeaderTip.GetHeaderAncestor(heightBlockSecured) != headerBlockSecured)
          heightMax = Math.Max(heightMax, chain.HeaderTip.Height);

        return null;
      });

      return headerTip.Height - heightMax;
    }

    static int GetHeightBlockFirst(Header headerTip, Reservation reservation)
    {
      Header header = headerTip;

      while (header.HeaderParent.Height >= reservation.HeightBitcoinReservation)
        header = header.HeaderPrevious;

      return header.Height + 1;
    }

    protected virtual List<Header> GetHeadersBitcoinCovered(int height)
    {
      List<Header> headersBitcoin = new();
      Header headerParent = Blockchain.ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(height - 1);

      if (headerParent == Blockchain.ChainRoot.HeaderRoot)
        return headersBitcoin;

      for (Header headerBitcoin = headerParent.HeaderParent; headerBitcoin != headerParent.HeaderPrevious.HeaderParent; headerBitcoin = headerBitcoin.HeaderPrevious)
        headersBitcoin.Add(headerBitcoin);

      headersBitcoin.Reverse();

      return headersBitcoin;
    }

    (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) WalkSettlements(int height, int countBlocksWalk, Func<int, List<Header>> getHeadersBitcoin)
    {
      SortedDictionary<byte[], Reservation> reservations = new(DatabaseAccounts.ComparerID);
      int heightBitcoinFirst = 0;
      int heightBitcoinLast = 0;

      for (int heightWalk = Math.Max(height - countBlocksWalk + 1, 1); heightWalk <= height; heightWalk += 1)
      {
        heightBitcoinFirst = heightBitcoinLast + 1;

        foreach (Header headerBitcoin in getHeadersBitcoin(heightWalk))
        {
          heightBitcoinLast = headerBitcoin.Height;

          CountPayments(headerBitcoin, reservations);

          foreach (TXOutputSettlement settlement in headerBitcoin.Settlements.Where(s => !s.IsPayment))
            if (AtomicSwaps.FindById(settlement.IDAtomicSwap) is AtomicSwap atomicSwap
              && atomicSwap.HeightCreated >= height - countBlocksWalk
              && atomicSwap.HeightCreated < heightWalk
              && headerBitcoin.Height <= atomicSwap.HeightBitcoinOpenLast
              && (!reservations.TryGetValue(atomicSwap.ID, out Reservation reservation)
                || reservation.HeightBitcoinPayment == null && reservation.HeightBitcoinDeadline <= headerBitcoin.Height))
              reservations[atomicSwap.ID] = new(atomicSwap, settlement.IDAccountReceive, headerBitcoin.Height, reservation.HeightDeadline - 1, heightWalk + TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES, int.MaxValue, null);

          CountPayments(headerBitcoin, reservations);
        }

        foreach (Reservation reservation in reservations.Values.Where(r => r.HeightDeadline == heightWalk && heightWalk <= Blockchain.ChainRoot.HeaderTipBlockchain.Height + 1).ToList())
          reservations[reservation.AtomicSwap.ID] = reservation with { HeightBitcoinDeadline = heightBitcoinLast };
      }

      return (reservations, heightBitcoinFirst, heightBitcoinLast);
    }

    static void CountPayments(Header headerBitcoin, SortedDictionary<byte[], Reservation> reservations)
    {
      foreach (TXOutputSettlement payment in headerBitcoin.Settlements.Where(s => s.IsPayment))
        if (reservations.TryGetValue(payment.IDAtomicSwap, out Reservation reservation)
          && reservation.HeightBitcoinPayment == null
          && payment.IDAccountReceive.IsAllBytesEqual(reservation.IDAccountReceive)
          && payment.OutputsPaid.Where(o => o.IDAccount.IsAllBytesEqual(reservation.AtomicSwap.IDAccountRefund)).Sum(o => (decimal)o.Value) >= reservation.AtomicSwap.AmountBitcoin
          && headerBitcoin.Height <= reservation.HeightBitcoinDeadline)
          reservations[payment.IDAtomicSwap] = reservation with { HeightBitcoinPayment = headerBitcoin.Height };
    }
  }
}
