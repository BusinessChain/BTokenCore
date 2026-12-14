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
    const string NAME_FIELD_ATOMIC_SWAP = "atomicSwap";
    const string NAME_FIELD_ID_RECORD = "iDRecord";
    const string NAME_FIELD_COUNTS = "counts";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_IS_SWEEP = "isSweep";
    const int SHIFT_INDEX_SEGMENT = 16 - COUNT_BITS_INDEX_SEGMENT;

    static readonly Comparer<byte[]> ComparerID = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

    LiteDatabase LiteDatabase;
    Segment[] Segments;
    ILiteCollection<BsonDocument> UndoStored;
    ILiteCollection<BsonDocument> BlockAppliedLastStored;
    ILiteCollection<BsonDocument> HeightInstalledStored;
    ILiteCollection<BsonDocument> CountsAccountsPerSegmentStored;
    HashSet<int> IndicesSegmentTouched = new();
    int[] CountsAccountsPerSegment;
    long CountAccountsMax;


    internal void Load(LiteDatabase storage)
    {
      LiteDatabase = storage;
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
      UndoStored.EnsureIndex(NAME_FIELD_HEIGHT);
      UndoStored.EnsureIndex(NAME_FIELD_ID_RECORD);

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

      foreach (Header headerCarried in sweeps.Select(s => s.header).OrderBy(h => h.Height).Skip(1))
      {
        headerFailed = headerCarried;
        int height = headerCarried.Height;

        InsertTXs(loadBlock(headerCarried), i => height > sweeps[i].header.Height, isLimitChecked: false);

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

    internal void InsertBlock(Block block, Func<int, List<Header>> getHeadersBitcoinCovered)
    {
      List<TXOutputNote> notesDue = ComputeNotesDue(block.Header.Height, getHeadersBitcoinCovered);
      List<TXOutputNote> notesCoinbase = block.TXs[0].TXOutputs.OfType<TXOutputNote>().ToList();

      notesCoinbase.ForEach(n => n.Serialize());

      if (notesCoinbase.Count != notesDue.Count || notesCoinbase.Zip(notesDue).Any(n => !n.First.Script.SequenceEqual(n.Second.Script)))
        throw new ProtocolException($"Notes of coinbase of block {block.Header.Hash.ToHexString()} differ from the due notes.");

      long rent = InsertTXs(block, i => true, isLimitChecked: true);
      VerifyCoinbase(block, rent);
      VerifyHashAccounts((HeaderBToken)block.Header);
    }

    internal List<TXOutputNote> ComputeNotesDue(int height, Func<int, List<Header>> getHeadersBitcoinCovered)
    {
      (Dictionary<byte[], AtomicSwap> atomicSwaps,
        Dictionary<byte[], (byte[] iDAccountReceive, int heightBitcoinDeadline)> reservations,
        List<(AtomicSwap atomicSwap, byte[] iDAccountReceive, int heightBitcoinPayment)> releases) = WalkSettlements(height, getHeadersBitcoinCovered);

      List<TXOutputNote> notesDue = releases.Select(r => new TXOutputNote
      {
        Kind = TXOutputNote.KIND_RELEASE,
        IDAtomicSwap = r.atomicSwap.ID,
        IDAccount = r.iDAccountReceive,
        Amount = r.atomicSwap.Value
      }).ToList();

      notesDue.AddRange(atomicSwaps.Values
        .Where(s => !reservations.ContainsKey(s.ID) && s.HeightCreated + TXOutputAtomicSwap.COUNT_BLOCKS_REFUND <= height)
        .OrderBy(s => s.ID, ComparerID)
        .Select(s => new TXOutputNote
        {
          Kind = TXOutputNote.KIND_REFUND,
          IDAtomicSwap = s.ID,
          IDAccount = s.IDAccountRefund,
          Amount = s.Value
        }));

      notesDue.ForEach(n => n.Serialize());

      return notesDue;
    }

    internal List<(AtomicSwap atomicSwap, (byte[] iDAccountReceive, int heightBitcoinDeadline)? reservation, (byte[] iDAccountReceive, int heightBitcoinPayment)? payment)> LoadAtomicSwaps(int height, Func<int, List<Header>> getHeadersBitcoin)
    {
      (Dictionary<byte[], AtomicSwap> atomicSwaps,
        Dictionary<byte[], (byte[] iDAccountReceive, int heightBitcoinDeadline)> reservations,
        List<(AtomicSwap atomicSwap, byte[] iDAccountReceive, int heightBitcoinPayment)> releases) = WalkSettlements(height, getHeadersBitcoin);

      return atomicSwaps.Values
        .Select(s => (s, reservations.TryGetValue(s.ID, out (byte[] iDAccountReceive, int heightBitcoinDeadline) reservation) ? reservation : ((byte[], int)?)null, ((byte[], int)?)null))
        .Concat(releases.Select(r => (r.atomicSwap, ((byte[], int)?)null, ((byte[], int)?)(r.iDAccountReceive, r.heightBitcoinPayment))))
        .OrderBy(e => e.Item1.ID, ComparerID)
        .ToList<(AtomicSwap, (byte[], int)?, (byte[], int)?)>();
    }

    (Dictionary<byte[], AtomicSwap> atomicSwaps,
      Dictionary<byte[], (byte[] iDAccountReceive, int heightBitcoinDeadline)> reservations,
      List<(AtomicSwap atomicSwap, byte[] iDAccountReceive, int heightBitcoinPayment)> releases) WalkSettlements(int height, Func<int, List<Header>> getHeadersBitcoin)
    {
      Dictionary<byte[], AtomicSwap> atomicSwaps = LiteDatabase.GetCollection<AtomicSwap>(NAME_COLLECTION_ATOMIC_SWAPS).FindAll()
        .ToDictionary(s => s.ID, new EqualityComparerByteArray());

      Dictionary<byte[], (byte[] iDAccountReceive, int heightBitcoinDeadline)> reservations = new(new EqualityComparerByteArray());

      List<(AtomicSwap atomicSwap, byte[] iDAccountReceive, int heightBitcoinPayment)> releases = new();

      for (int heightWalk = atomicSwaps.Values.Select(s => s.HeightCreated + 1).DefaultIfEmpty(height + 1).Min(); heightWalk <= height; heightWalk += 1)
        foreach (Header headerBitcoin in getHeadersBitcoin(heightWalk))
        {
          foreach (TXOutputSettlement payment in headerBitcoin.Settlements.Where(s => s.IsPayment))
            if (atomicSwaps.TryGetValue(payment.IDAtomicSwap, out AtomicSwap atomicSwap)
              && reservations.TryGetValue(atomicSwap.ID, out (byte[] iDAccountReceive, int heightBitcoinDeadline) reservation)
              && payment.IDAccountReceive.IsAllBytesEqual(reservation.iDAccountReceive)
              && payment.OutputsPaid.Where(o => o.IDAccount.IsAllBytesEqual(atomicSwap.IDAccountRefund)).Sum(o => (decimal)o.Value) >= atomicSwap.AmountBitcoin
              && headerBitcoin.Height <= reservation.heightBitcoinDeadline)
            {
              if (heightWalk == height)
                releases.Add((atomicSwap, reservation.iDAccountReceive, headerBitcoin.Height));

              atomicSwaps.Remove(atomicSwap.ID);
              reservations.Remove(atomicSwap.ID);
            }

          foreach (byte[] iDAtomicSwap in reservations.Where(r => r.Value.heightBitcoinDeadline == headerBitcoin.Height).Select(r => r.Key).ToList())
            reservations.Remove(iDAtomicSwap);

          foreach (TXOutputSettlement reservation in headerBitcoin.Settlements.Where(s => !s.IsPayment))
            if (atomicSwaps.TryGetValue(reservation.IDAtomicSwap, out AtomicSwap atomicSwap)
              && atomicSwap.HeightCreated < heightWalk
              && !reservations.ContainsKey(atomicSwap.ID)
              && heightWalk < atomicSwap.HeightCreated + TXOutputAtomicSwap.COUNT_BLOCKS_REFUND)
              reservations.Add(atomicSwap.ID, (reservation.IDAccountReceive, headerBitcoin.Height + atomicSwap.CountBlocksReservationExpires));
        }

      return (atomicSwaps, reservations, releases);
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

      for (int i = 0; i < block.TXs.Count; i += 1)
      {
        TXBToken tX = (TXBToken)block.TXs[i];

        if (!tX.IsHeightValid(height))
          throw new ProtocolException($"TX {tX.Hash.ToHexString()} with LockTime {tX.LockTime} is invalid at height {height}.");

        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0 && isSegmentApplied(GetIndexSegment(tXOutputP2PKH.IDAccount)))
            ChangeBalance(tXOutputP2PKH.IDAccount, height, tXOutputP2PKH.Value, isLimitChecked: true);
          else if (tXOutput is TXOutputAtomicSwap tXOutputAtomicSwap && isSegmentApplied(GetIndexSegment(tXOutputAtomicSwap.IDAtomicSwap)))
            CreateAtomicSwap(tXOutputAtomicSwap, tX.IDAccountSource, height, isLimitChecked);

        if (i > 0 && isSegmentApplied(GetIndexSegment(tX.IDAccountSource)))
        {
          Account accountSource = Segments[GetIndexSegment(tX.IDAccountSource)].LoadAccount(tX.IDAccountSource, height)
            ?? throw new ProtocolException($"Account {tX.IDAccountSource.ToHexString()} not found in database.");

          accountSource.SpendTX(tX);
          WriteAccount(accountSource, height);
        }
      }

      foreach (TXOutputNote tXOutputNote in block.TXs[0].TXOutputs.OfType<TXOutputNote>())
        ApplyNote(tXOutputNote, height, isSegmentApplied);

      foreach (int indexSegment in IndicesSegmentTouched)
        CountsAccountsPerSegment[indexSegment] -= Segments[indexSegment].FinishBlock(height);

      StoreCountsAccountsPerSegment();

      UndoStored.DeleteMany(Query.LT(NAME_FIELD_HEIGHT, height - COUNT_MAX_BLOCKS_STORED + 1));

      return rent;
    }

    internal void RollBack(Header header)
    {
      int height = header.Height;

      IEnumerable<IGrouping<int, BsonDocument>> documentsUndoPerSegment = UndoStored.Query()
        .Where(Query.EQ(NAME_FIELD_HEIGHT, height))
        .OrderBy(NAME_FIELD_IS_SWEEP)
        .ToEnumerable()
        .GroupBy(d => GetIndexSegment(d[NAME_FIELD_ID_RECORD].AsBinary))
        .ToList();

      LoadCountsAccountsPerSegment();

      foreach (IGrouping<int, BsonDocument> documentsUndo in documentsUndoPerSegment)
        CountsAccountsPerSegment[documentsUndo.Key] += Segments[documentsUndo.Key].RollBack(documentsUndo);

      StoreCountsAccountsPerSegment();

      UndoStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));

      SetBlockAppliedLast(height - 1, header.HashPrevious);
    }

    void CountRecordCreated(byte[] iD, int indexSegment, bool isLimitChecked)
    {
      if (isLimitChecked && CountsAccountsPerSegment[indexSegment] + 1 > CountAccountsMax)
        throw new ProtocolException($"Record {iD.ToHexString()} exceeds the limit of {CountAccountsMax} accounts in segment {indexSegment}.");

      CountsAccountsPerSegment[indexSegment] += 1;
    }

    internal int CountAtomicSwaps()
    {
      return LiteDatabase.GetCollection<AtomicSwap>(NAME_COLLECTION_ATOMIC_SWAPS).Count();
    }

    void CreateAtomicSwap(TXOutputAtomicSwap tXOutputAtomicSwap, byte[] iDAccountRefund, int height, bool isLimitChecked)
    {
      if (isLimitChecked && CountAtomicSwaps() >= TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX)
        throw new ProtocolException($"Atomic swap {tXOutputAtomicSwap.IDAtomicSwap.ToHexString()} exceeds the limit of {TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX} live atomic swaps.");

      int indexSegment = GetIndexSegment(tXOutputAtomicSwap.IDAtomicSwap);

      CountRecordCreated(tXOutputAtomicSwap.IDAtomicSwap, indexSegment, isLimitChecked);

      GetSegmentWritable(indexSegment).CreateAtomicSwap(tXOutputAtomicSwap, iDAccountRefund, height);
    }

    void ApplyNote(TXOutputNote tXOutputNote, int height, Func<int, bool> isSegmentApplied)
    {
      int indexSegment = GetIndexSegment(tXOutputNote.IDAtomicSwap);

      if (isSegmentApplied(indexSegment))
      {
        GetSegmentWritable(indexSegment).ApplyNote(tXOutputNote);
        CountsAccountsPerSegment[indexSegment] -= 1;
      }

      if (isSegmentApplied(GetIndexSegment(tXOutputNote.IDAccount)))
        ChangeBalance(tXOutputNote.IDAccount, height, tXOutputNote.Amount, isLimitChecked: false);
    }

    void ChangeBalance(byte[] iDAccount, int height, long valueChange, bool isLimitChecked)
    {
      int indexSegment = GetIndexSegment(iDAccount);
      Account account = Segments[indexSegment].LoadAccount(iDAccount, height);

      if (account == null)
      {
        CountRecordCreated(iDAccount, indexSegment, isLimitChecked);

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
      return SHA256.HashData(Segment.SerializeSegment([], []));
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

      return (CountsAccountsPerSegment, ComputeCountAccountsMax(CountsAccountsPerSegment));
    }
  }
}
