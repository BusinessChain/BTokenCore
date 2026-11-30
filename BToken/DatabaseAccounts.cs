using LiteDB;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected partial class DatabaseAccounts
  {
    const string NAME_COLLECTION = "accounts";
    const string NAME_COLLECTION_UNDO = "accountsUndo";
    const string NAME_COLLECTION_BLOCK_APPLIED_LAST = "accountsBlockAppliedLast";
    const string NAME_COLLECTION_HEIGHT_INSTALLED = "accountsHeightInstalled";
    const string NAME_FIELD_ACCOUNT = "account";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_IS_SWEEP = "isSweep";
    const string PATH_ID_ACCOUNT_UNDO = "$." + NAME_FIELD_ACCOUNT + "." + NAME_FIELD_ID;
    const int SHIFT_INDEX_SEGMENT = 16 - COUNT_BITS_INDEX_SEGMENT;

    LiteDatabase LiteDatabase;
    Segment[] Segments;
    ILiteCollection<BsonDocument> AccountsStored;
    ILiteCollection<BsonDocument> UndoStored;
    ILiteCollection<BsonDocument> BlockAppliedLastStored;
    ILiteCollection<BsonDocument> HeightInstalledStored;
    HashSet<int> IndicesSegmentTouched = new();
    long CountAccountsMax;


    internal void Load(LiteDatabase storage)
    {
      LiteDatabase = storage;
      AccountsStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION);
      UndoStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_UNDO);
      BlockAppliedLastStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      HeightInstalledStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_HEIGHT_INSTALLED);

      if (BlockAppliedLastStored.FindById(0) != null)
        OpenAccounts();
      else
        Drop();
    }

    void OpenAccounts()
    {
      UndoStored.EnsureIndex(NAME_FIELD_HEIGHT);
      UndoStored.EnsureIndex(PATH_ID_ACCOUNT_UNDO);

      Segments = new Segment[COUNT_SEGMENTS];

      for (int i = 0; i < COUNT_SEGMENTS; i += 1)
        Segments[i] = new Segment(LiteDatabase, i);
    }

    internal void Drop()
    {
      LiteDatabase.DropCollection(NAME_COLLECTION);
      LiteDatabase.DropCollection(NAME_COLLECTION_UNDO);
      LiteDatabase.DropCollection(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      LiteDatabase.DropCollection(NAME_COLLECTION_HEIGHT_INSTALLED);
      Segments = null;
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

      for (int i = 0; i < sweeps.Count; i += 1)
        Segments[i].Install(sweeps[i].segment);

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

    internal long LoadRentSweep(int height)
    {
      return Segments[height % COUNT_SEGMENTS].ComputeSweep(height).rent;
    }

    long InsertTXs(Block block, Func<int, bool> isSegmentApplied, bool isLimitChecked)
    {
      IndicesSegmentTouched.Clear();

      int height = block.Header.Height;

      SetBlockAppliedLast(height, block.Header.Hash);

      int indexSegmentSweep = height % COUNT_SEGMENTS;
      long rent = 0;

      if (isSegmentApplied(indexSegmentSweep))
        rent = GetSegmentWritable(indexSegmentSweep).Sweep(height);

      CountAccountsMax = isLimitChecked ? ComputeCountAccountsMax(AccountsStored.Count()) : long.MaxValue;

      for (int i = 0; i < block.TXs.Count; i += 1)
      {
        TXBToken tX = (TXBToken)block.TXs[i];

        if (!tX.IsLockTimeValid(height))
          throw new ProtocolException($"Anchor TX {tX.Hash.ToHexString()} with LockTime {tX.LockTime} is invalid at height {height}.");

        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0 && isSegmentApplied(GetIndexSegment(tXOutputP2PKH.IDAccount)))
            ChangeBalance(tXOutputP2PKH.IDAccount, height, tXOutputP2PKH.Value);

        if (i > 0 && isSegmentApplied(GetIndexSegment(tX.IDAccountSource)))
        {
          Account accountSource = Segments[GetIndexSegment(tX.IDAccountSource)].LoadAccount(tX.IDAccountSource, height)
            ?? throw new ProtocolException($"Account {tX.IDAccountSource.ToHexString()} not found in database.");

          accountSource.SpendTX(tX);
          WriteAccount(accountSource, height);
        }
      }

      foreach (int indexSegment in IndicesSegmentTouched)
        Segments[indexSegment].FinishBlock(height);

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
        .GroupBy(d => GetIndexSegment(d[NAME_FIELD_ACCOUNT][NAME_FIELD_ID].AsBinary))
        .ToList();

      foreach (IGrouping<int, BsonDocument> documentsUndo in documentsUndoPerSegment)
        Segments[documentsUndo.Key].RollBack(documentsUndo);

      UndoStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));

      SetBlockAppliedLast(height - 1, header.HashPrevious);
    }

    void ChangeBalance(byte[] iDAccount, int height, long valueChange)
    {
      int indexSegment = GetIndexSegment(iDAccount);
      Account account = Segments[indexSegment].LoadAccount(iDAccount, height);

      if (account == null)
      {
        if (Segments[indexSegment].CountAccounts() + 1 > CountAccountsMax)
          throw new ProtocolException($"Account {iDAccount.ToHexString()} exceeds the limit of {CountAccountsMax} accounts in segment {indexSegment}.");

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
      return SHA256.HashData(LeanModel.SerializeSegment(0, []));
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

    static long ComputeCountAccountsMax(long countAccountsTotal)
    {
      return Math.Max(countAccountsTotal * 5 / (4 * COUNT_SEGMENTS), countAccountsTotal / COUNT_SEGMENTS + 100);
    }

    internal (int[] countsAccount, long countAccountsMax) LoadCountsAccountsPerSegmentNext()
    {
      int heightNext = GetHeightBlockAppliedLast() + 1;
      int[] countsAccount = new int[COUNT_SEGMENTS];

      for (int i = 0; i < COUNT_SEGMENTS; i += 1)
        countsAccount[i] = Segments[i].CountAccounts();

      countsAccount[heightNext % COUNT_SEGMENTS] -= Segments[heightNext % COUNT_SEGMENTS].ComputeSweep(heightNext).countAccountsSwept;

      return (countsAccount, ComputeCountAccountsMax(countsAccount.Sum(c => (long)c)));
    }
  }
}
