using LiteDB;
using System.Runtime.InteropServices;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected partial class DatabaseAccounts
  {
    const string NAME_COLLECTION = "accounts";
    const string NAME_COLLECTION_ATOMIC_SWAPS = "atomicSwaps";
    const string NAME_COLLECTION_UNDO = "accountsUndo";
    const string NAME_COLLECTION_BLOCK_APPLIED_LAST = "accountsBlockAppliedLast";
    const string NAME_COLLECTION_HEIGHT_INSTALLED = "accountsHeightInstalled";
    const string NAME_COLLECTION_COUNTS = "accountsCounts";
    const string NAME_FIELD_ACCOUNT = "account";
    const string PATH_ID_ACCOUNT_UNDO = "$." + NAME_FIELD_ACCOUNT + "." + NAME_FIELD_ID;
    const string NAME_FIELD_COUNTS = "counts";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_IS_SWEEP = "isSweep";
    const int SHIFT_INDEX_SEGMENT = 16 - COUNT_BITS_INDEX_SEGMENT;

    static readonly Comparer<byte[]> ComparerID = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

    LiteDatabase LiteDatabase;
    Segment[] Segments;
    ILiteCollection<AtomicSwap> AtomicSwaps;
    ILiteCollection<BsonDocument> UndoStored;
    ILiteCollection<BsonDocument> BlockAppliedLastStored;
    ILiteCollection<BsonDocument> HeightInstalledStored;
    ILiteCollection<BsonDocument> CountsAccountsPerSegmentStored;
    HashSet<int> IndicesSegmentTouched = new();
    int[] CountsAccountsPerSegment;
    long CountAccountsMax;
    Func<int, List<Header>> GetHeadersBitcoinCovered;
    List<(byte[] iDAccount, long value)> CreditsNext;

    record struct Reservation(AtomicSwap AtomicSwap, byte[] IDAccountReceive, int HeightBitcoinDeadline, int? HeightBitcoinPayment);


    internal void Load(LiteDatabase storage, Func<int, List<Header>> getHeadersBitcoinCovered)
    {
      LiteDatabase = storage;
      GetHeadersBitcoinCovered = getHeadersBitcoinCovered;
      AtomicSwaps = LiteDatabase.GetCollection<AtomicSwap>(NAME_COLLECTION_ATOMIC_SWAPS);
      UndoStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_UNDO);
      BlockAppliedLastStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      HeightInstalledStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_HEIGHT_INSTALLED);
      CountsAccountsPerSegmentStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_COUNTS);

      if (BlockAppliedLastStored.FindById(0) != null)
        OpenAccounts();
      else
        Drop();
    }

    void OpenAccounts()
    {
      AtomicSwaps.EnsureIndex(nameof(AtomicSwap.HeightCreated));
      UndoStored.EnsureIndex(NAME_FIELD_HEIGHT);
      UndoStored.EnsureIndex(PATH_ID_ACCOUNT_UNDO);

      Segments = new Segment[COUNT_SEGMENTS];

      for (int i = 0; i < COUNT_SEGMENTS; i += 1)
        Segments[i] = new Segment(LiteDatabase, i);
    }

    internal void Drop()
    {
      LiteDatabase.DropCollection(NAME_COLLECTION);
      LiteDatabase.DropCollection(NAME_COLLECTION_ATOMIC_SWAPS);
      LiteDatabase.DropCollection(NAME_COLLECTION_UNDO);
      LiteDatabase.DropCollection(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      LiteDatabase.DropCollection(NAME_COLLECTION_HEIGHT_INSTALLED);
      LiteDatabase.DropCollection(NAME_COLLECTION_COUNTS);
      Segments = null;
    }

    void LoadCountsAccountsPerSegment()
    {
      CountsAccountsPerSegment = CountsAccountsPerSegmentStored.FindById(0) is BsonDocument document
        ? MemoryMarshal.Cast<byte, int>(document[NAME_FIELD_COUNTS].AsBinary).ToArray()
        : new int[COUNT_SEGMENTS];
    }

    void StoreCountsAccountsPerSegment()
    {
      CountsAccountsPerSegmentStored.Upsert(new BsonDocument
      {
        [NAME_FIELD_ID] = 0,
        [NAME_FIELD_COUNTS] = MemoryMarshal.AsBytes(CountsAccountsPerSegment.AsSpan()).ToArray()
      });
    }

    internal int GetHeightBlockAppliedLast()
    {
      return BlockAppliedLastStored.FindById(0)?[NAME_FIELD_HEIGHT].AsInt32 ?? 0;
    }

    void SetBlockAppliedLast(int height, byte[] hashBlock)
    {
      CreditsNext = null;

      BlockAppliedLastStored.Upsert(new BsonDocument { [NAME_FIELD_ID] = 0, [NAME_FIELD_HEIGHT] = height, [NAME_FIELD_HASH_BLOCK] = hashBlock });
    }

    internal byte[] GetHashBlockAppliedLast()
    {
      return BlockAppliedLastStored.FindById(0)[NAME_FIELD_HASH_BLOCK].AsBinary;
    }

    internal int GetHeightInstalled()
    {
      return HeightInstalledStored.FindById(0)?[NAME_FIELD_HEIGHT].AsInt32 ?? 0;
    }

    internal bool Exists()
    {
      return Segments != null;
    }

    internal byte[] SerializeSegmentAtHeight(int height)
    {
      int heightBlockAppliedLast = GetHeightBlockAppliedLast();

      if (height > heightBlockAppliedLast
        || height < heightBlockAppliedLast - COUNT_MAX_BLOCKS_STORED
        || height < GetHeightInstalled())
        return null;

      return Segments[height % COUNT_SEGMENTS].SerializeAtHeight(height);
    }

    internal static bool IsSegmentValid(byte[] segment, int indexSegment)
    {
      return Segment.IsSegmentValid(segment, indexSegment);
    }

    internal void Install(
      IList<(byte[] segment, Header header)> sweeps,
      Header headerAppliedLast,
      Func<Header, Block> loadBlock,
      out Header headerFailed)
    {
      headerFailed = null;

      OpenAccounts();
      SetBlockAppliedLast(headerAppliedLast.Height, headerAppliedLast.Hash);
      HeightInstalledStored.Upsert(new BsonDocument { [NAME_FIELD_ID] = 0, [NAME_FIELD_HEIGHT] = headerAppliedLast.Height });

      CountsAccountsPerSegment = new int[COUNT_SEGMENTS];

      for (int i = 0; i < sweeps.Count; i += 1)
        CountsAccountsPerSegment[i] = Segments[i].Install(sweeps[i].segment);

      StoreCountsAccountsPerSegment();

      if (sweeps.Count == 0)
        return;

      List<Header> headersReplayed = new();

      for (Header header = headerAppliedLast; headersReplayed.Count < COUNT_SEGMENTS + TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX - 1; header = header.HeaderPrevious)
        headersReplayed.Add(header);

      headersReplayed.Reverse();

      foreach (Header headerReplayed in headersReplayed)
      {
        headerFailed = headerReplayed;
        int height = headerReplayed.Height;

        InsertTXs(loadBlock(headerReplayed), i => height > sweeps[i].header.Height, isLimitChecked: false);

        UndoStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));
      }
    }

    internal Account LoadAccount(byte[] iDAccount, int heightAccountCreated)
    {
      return Segments[GetIndexSegment(iDAccount)].LoadAccount(iDAccount, GetHeightBlockAppliedLast()) ?? new()
      {
        ID = iDAccount,
        HeightAccountCreated = heightAccountCreated
      };
    }

    internal Account LoadAccountNext(byte[] iDAccount)
    {
      Account account = LoadAccountSwept(iDAccount);

      foreach ((_, long value) in GetCreditsNext().Where(c => c.iDAccount.IsAllBytesEqual(iDAccount)))
      {
        account ??= new()
        {
          ID = iDAccount,
          HeightAccountCreated = GetHeightBlockAppliedLast() + 1
        };

        account.Balance += value;
      }

      return account;
    }

    Account LoadAccountSwept(byte[] iDAccount)
    {
      Account account = Segments[GetIndexSegment(iDAccount)].LoadAccount(iDAccount, GetHeightBlockAppliedLast() + 1);

      return account?.Balance > 0 ? account : null;
    }

    internal (long rentCharged, int heightSweepNext, long rentSweepNext) GetRent(byte[] iDAccount)
    {
      return Segments[GetIndexSegment(iDAccount)].GetRent(iDAccount, GetHeightBlockAppliedLast());
    }

    internal int GetIndexSegmentSweepNext()
    {
      return (GetHeightBlockAppliedLast() + 1) % COUNT_SEGMENTS;
    }

    void WriteAccount(Account account, int height)
    {
      GetSegmentWritable(GetIndexSegment(account.ID)).WriteAccount(account, height);
    }

    Segment GetSegmentWritable(int indexSegment)
    {
      if (IndicesSegmentTouched.Add(indexSegment))
        Segments[indexSegment].ClearUndo();

      return Segments[indexSegment];
    }

    internal void InsertBlock(Block block)
    {
      long rent = InsertTXs(block, i => true, isLimitChecked: true);
      VerifyCoinbase(block, rent);
      VerifyHashAccounts((HeaderBToken)block.Header);
    }

    internal List<(byte[] iDAccount, long value)> GetCreditsNext()
    {
      if (!Exists())
        return [];

      return CreditsNext ??= ComputeCredits(GetHeightBlockAppliedLast() + 1);
    }

    List<(byte[] iDAccount, long value)> ComputeCredits(int height)
    {
      (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) = WalkSettlements(height, TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX, GetHeadersBitcoinCovered);

      int heightCreatedRefund = height - TXOutputAtomicSwap.COUNT_BLOCKS_REFUND;

      IEnumerable<AtomicSwap> atomicSwapsUnreserved = AtomicSwaps.Find(Query.EQ(nameof(AtomicSwap.HeightCreated), heightCreatedRefund))
        .Where(s => !reservations.TryGetValue(s.ID, out Reservation reservation)
          || reservation.HeightBitcoinPayment == null && reservation.HeightBitcoinDeadline <= heightBitcoinLast);

      IEnumerable<AtomicSwap> atomicSwapsUnpaid = reservations.Values
        .Where(r => r.AtomicSwap.HeightCreated < heightCreatedRefund
          && r.HeightBitcoinPayment == null
          && r.HeightBitcoinDeadline >= heightBitcoinFirst
          && r.HeightBitcoinDeadline <= heightBitcoinLast)
        .Select(r => r.AtomicSwap);

      return reservations.Values
        .Where(r => r.HeightBitcoinPayment >= heightBitcoinFirst)
        .Select(r => (r.IDAccountReceive, r.AtomicSwap.Value))
        .Concat(atomicSwapsUnreserved.Concat(atomicSwapsUnpaid).Select(s => (s.IDAccountRefund, s.Value)))
        .ToList();
    }

    internal List<(AtomicSwap atomicSwap, (byte[] iDAccountReceive, int heightBitcoinDeadline)? reservation, (byte[] iDAccountReceive, int heightBitcoinPayment)? payment, bool isFinished)> LoadAtomicSwaps(int height, Func<int, List<Header>> getHeadersBitcoin)
    {
      const int COUNT_BLOCKS_WALK = TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX + TXOutputAtomicSwap.COUNT_BLOCKS_LISTED_FINISHED;

      (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) = WalkSettlements(height, COUNT_BLOCKS_WALK, getHeadersBitcoin);

      int heightEarlier = Math.Max(height - TXOutputAtomicSwap.COUNT_BLOCKS_LISTED_FINISHED, 1);
      int heightBitcoinFirstEarlier = getHeadersBitcoin(heightEarlier).FirstOrDefault()?.Height ?? 0;

      static bool IsFinished(AtomicSwap atomicSwap, Reservation reservation, int height, int heightBitcoinFirst)
      {
        return reservation.HeightBitcoinPayment < heightBitcoinFirst
          || atomicSwap.HeightCreated + TXOutputAtomicSwap.COUNT_BLOCKS_REFUND < height && reservation.HeightBitcoinDeadline < heightBitcoinFirst;
      }

      return AtomicSwaps.Find(Query.GTE(nameof(AtomicSwap.HeightCreated), height - COUNT_BLOCKS_WALK))
        .Select(s => (atomicSwap: s, reservation: reservations.GetValueOrDefault(s.ID)))
        .Where(e => !IsFinished(e.atomicSwap, e.reservation, heightEarlier, heightBitcoinFirstEarlier))
        .OrderBy(e => e.atomicSwap.ID, ComparerID)
        .Select(e => (
          e.atomicSwap,
          e.reservation.HeightBitcoinPayment == null && e.reservation.HeightBitcoinDeadline > heightBitcoinLast
            ? (e.reservation.IDAccountReceive, e.reservation.HeightBitcoinDeadline)
            : ((byte[], int)?)null,
          e.reservation.HeightBitcoinPayment is int heightBitcoinPayment
            ? (e.reservation.IDAccountReceive, heightBitcoinPayment)
            : ((byte[], int)?)null,
          IsFinished(e.atomicSwap, e.reservation, height, heightBitcoinFirst)))
        .ToList();
    }

    (SortedDictionary<byte[], Reservation> reservations, int heightBitcoinFirst, int heightBitcoinLast) WalkSettlements(int height, int countBlocksWalk, Func<int, List<Header>> getHeadersBitcoin)
    {
      SortedDictionary<byte[], Reservation> reservations = new(ComparerID);
      int heightBitcoinFirst = 0;
      int heightBitcoinLast = 0;

      for (int heightWalk = Math.Max(height - countBlocksWalk + 1, 1); heightWalk <= height; heightWalk += 1)
      {
        heightBitcoinFirst = heightBitcoinLast + 1;

        foreach (Header headerBitcoin in getHeadersBitcoin(heightWalk))
        {
          heightBitcoinLast = headerBitcoin.Height;

          foreach (TXOutputSettlement payment in headerBitcoin.Settlements.Where(s => s.IsPayment))
            if (reservations.TryGetValue(payment.IDAtomicSwap, out Reservation reservation)
              && reservation.HeightBitcoinPayment == null
              && payment.IDAccountReceive.IsAllBytesEqual(reservation.IDAccountReceive)
              && payment.OutputsPaid.Where(o => o.IDAccount.IsAllBytesEqual(reservation.AtomicSwap.IDAccountRefund)).Sum(o => (decimal)o.Value) >= reservation.AtomicSwap.AmountBitcoin
              && headerBitcoin.Height <= reservation.HeightBitcoinDeadline)
              reservations[payment.IDAtomicSwap] = reservation with { HeightBitcoinPayment = headerBitcoin.Height };

          foreach (TXOutputSettlement settlement in headerBitcoin.Settlements.Where(s => !s.IsPayment))
            if (AtomicSwaps.FindById(settlement.IDAtomicSwap) is AtomicSwap atomicSwap
              && atomicSwap.HeightCreated >= height - countBlocksWalk
              && atomicSwap.HeightCreated < heightWalk
              && heightWalk < atomicSwap.HeightCreated + TXOutputAtomicSwap.COUNT_BLOCKS_REFUND
              && (!reservations.TryGetValue(atomicSwap.ID, out Reservation reservation)
                || reservation.HeightBitcoinPayment == null && reservation.HeightBitcoinDeadline <= headerBitcoin.Height))
              reservations[atomicSwap.ID] = new(atomicSwap, settlement.IDAccountReceive, headerBitcoin.Height + atomicSwap.CountBlocksReservationExpires, null);
        }
      }

      return (reservations, heightBitcoinFirst, heightBitcoinLast);
    }

    internal long LoadRentSweep(int height)
    {
      return Segments[height % COUNT_SEGMENTS].ComputeSweep(height).rent;
    }

    long InsertTXs(Block block, Func<int, bool> isSegmentApplied, bool isLimitChecked)
    {
      IndicesSegmentTouched.Clear();

      int height = block.Header.Height;

      SetBlockAppliedLast(height, block.Header.Hash);
      LoadCountsAccountsPerSegment();

      int indexSegmentSweep = height % COUNT_SEGMENTS;
      long rent = 0;

      if (isSegmentApplied(indexSegmentSweep))
      {
        (int countAccountsSwept, rent) = GetSegmentWritable(indexSegmentSweep).Sweep(height);
        CountsAccountsPerSegment[indexSegmentSweep] -= countAccountsSwept;
      }

      CountAccountsMax = isLimitChecked ? ComputeCountAccountsMax(CountsAccountsPerSegment) : long.MaxValue;

      foreach ((byte[] iDAccount, long value) in ComputeCredits(height).Where(c => isSegmentApplied(GetIndexSegment(c.iDAccount))))
        ChangeBalance(iDAccount, height, value, isLimitChecked: false);

      for (int i = 0; i < block.TXs.Count; i += 1)
      {
        TXBToken tX = (TXBToken)block.TXs[i];

        if (!tX.IsHeightValid(height))
          throw new ProtocolException($"TX {tX.Hash.ToHexString()} with LockTime {tX.LockTime} is invalid at height {height}.");

        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0 && isSegmentApplied(GetIndexSegment(tXOutputP2PKH.IDAccount)))
            ChangeBalance(tXOutputP2PKH.IDAccount, height, tXOutputP2PKH.Value, isLimitChecked: true);
          else if (tXOutput is TXOutputAtomicSwap tXOutputAtomicSwap)
            AtomicSwaps.Upsert(new AtomicSwap
            {
              ID = tXOutputAtomicSwap.ID,
              Value = tXOutputAtomicSwap.Value,
              AmountBitcoin = tXOutputAtomicSwap.AmountBitcoin,
              IDAccountRefund = tX.IDAccountSource,
              CountBlocksReservationExpires = tXOutputAtomicSwap.CountBlocksReservationExpires,
              HeightCreated = height
            });

        if (i > 0 && isSegmentApplied(GetIndexSegment(tX.IDAccountSource)))
        {
          Account accountSource = Segments[GetIndexSegment(tX.IDAccountSource)].LoadAccount(tX.IDAccountSource, height)
            ?? throw new ProtocolException($"Account {tX.IDAccountSource.ToHexString()} not found in database.");

          accountSource.SpendTX(tX);
          WriteAccount(accountSource, height);
        }
      }

      foreach (int indexSegment in IndicesSegmentTouched)
        CountsAccountsPerSegment[indexSegment] -= Segments[indexSegment].FinishBlock(height);

      StoreCountsAccountsPerSegment();

      int heightPrune = height - COUNT_MAX_BLOCKS_STORED + 1;

      UndoStored.DeleteMany(Query.LT(NAME_FIELD_HEIGHT, heightPrune));
      AtomicSwaps.DeleteMany(Query.LT(nameof(AtomicSwap.HeightCreated), heightPrune - TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX));

      return rent;
    }

    internal void RollBack(Header header)
    {
      int height = header.Height;

      IEnumerable<IGrouping<int, BsonDocument>> documentsUndoPerSegment = UndoStored.Query()
        .Where(Query.EQ(NAME_FIELD_HEIGHT, height))
        .OrderBy(NAME_FIELD_IS_SWEEP)
        .ToEnumerable()
        .GroupBy(d => GetIndexSegment(d[NAME_FIELD_ACCOUNT][NAME_FIELD_ID].AsBinary))
        .ToList();

      LoadCountsAccountsPerSegment();

      foreach (IGrouping<int, BsonDocument> documentsUndo in documentsUndoPerSegment)
        CountsAccountsPerSegment[documentsUndo.Key] += Segments[documentsUndo.Key].RollBack(documentsUndo);

      StoreCountsAccountsPerSegment();

      UndoStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));
      AtomicSwaps.DeleteMany(Query.EQ(nameof(AtomicSwap.HeightCreated), height));

      SetBlockAppliedLast(height - 1, header.HashPrevious);
    }

    void ChangeBalance(byte[] iDAccount, int height, long valueChange, bool isLimitChecked)
    {
      int indexSegment = GetIndexSegment(iDAccount);
      Account account = Segments[indexSegment].LoadAccount(iDAccount, height);

      if (account == null)
      {
        if (isLimitChecked && CountsAccountsPerSegment[indexSegment] + 1 > CountAccountsMax)
          throw new ProtocolException($"Account {iDAccount.ToHexString()} exceeds the limit of {CountAccountsMax} accounts in segment {indexSegment}.");

        CountsAccountsPerSegment[indexSegment] += 1;

        account = new()
        {
          ID = iDAccount,
          HeightAccountCreated = height
        };
      }

      account.Balance += valueChange;
      WriteAccount(account, height);
    }

    internal byte[] ComputeHash(Block block)
    {
      LiteDatabase.BeginTrans();

      try
      {
        InsertTXs(block, i => true, isLimitChecked: true);
        return Segments[block.Header.Height % COUNT_SEGMENTS].ComputeHash();
      }
      finally
      {
        LiteDatabase.Rollback();
      }
    }

    internal static byte[] ComputeHashSegmentEmpty()
    {
      return SHA256.HashData(Segment.SerializeSegment([]));
    }

    void VerifyHashAccounts(HeaderBToken header)
    {
      int indexSegment = header.Height % COUNT_SEGMENTS;

      if (!Segments[indexSegment].ComputeHash().IsAllBytesEqual(header.HashAccounts))
        throw new ProtocolException($"Hash of segment {indexSegment} not equal to HashAccounts of block {header.Hash.ToHexString()}.");
    }

    internal static int GetIndexSegment(byte[] iD)
    {
      return (iD[0] << 8 | iD[1]) >> SHIFT_INDEX_SEGMENT;
    }

    static long ComputeCountAccountsMax(int[] countsAccount)
    {
      long countAccountsTotal = countsAccount.Sum(c => (long)c);

      return Math.Max(countAccountsTotal * 5 / (4 * COUNT_SEGMENTS), countAccountsTotal / COUNT_SEGMENTS + 100);
    }

    internal (int[] countsAccount, long countAccountsMax) LoadCountsAccountsPerSegmentNext()
    {
      int heightNext = GetHeightBlockAppliedLast() + 1;

      LoadCountsAccountsPerSegment();

      CountsAccountsPerSegment[heightNext % COUNT_SEGMENTS] -= Segments[heightNext % COUNT_SEGMENTS].ComputeSweep(heightNext).countAccountsSwept;

      long countAccountsMax = ComputeCountAccountsMax(CountsAccountsPerSegment);

      foreach (byte[] iDAccount in GetCreditsNext().Select(c => c.iDAccount).Distinct(new EqualityComparerByteArray()).Where(id => LoadAccountSwept(id) == null))
        CountsAccountsPerSegment[GetIndexSegment(iDAccount)] += 1;

      return (CountsAccountsPerSegment, countAccountsMax);
    }
  }
}
