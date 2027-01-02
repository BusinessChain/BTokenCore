using LiteDB;
using System.Runtime.InteropServices;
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
    const string NAME_COLLECTION_COUNTS = "accountsCounts";
    const string NAME_FIELD_ACCOUNT = "account";
    const string PATH_ID_ACCOUNT_UNDO = "$." + NAME_FIELD_ACCOUNT + "." + NAME_FIELD_ID;
    const string PATH_CUSTOM_TOKENS = "$." + nameof(Account.CustomTokens) + ".";
    const string PATH_IDS_CUSTOM_TOKEN_HELD = PATH_CUSTOM_TOKENS + CustomTokens.PATH_IDS_CUSTOM_TOKEN;
    const string PATH_IDS_CUSTOM_TOKEN_OFFERED = PATH_CUSTOM_TOKENS + CustomTokens.PATH_IDS_CUSTOM_TOKEN_OFFERED;
    const string PATH_IDS_CUSTOM_TOKEN_ISSUED = PATH_CUSTOM_TOKENS + CustomTokens.PATH_IDS_CUSTOM_TOKEN_ISSUED;
    const string PATH_NAMES_ISSUED = PATH_CUSTOM_TOKENS + CustomTokens.PATH_NAMES_ISSUED;
    const string PATH_IDS_ACCOUNT_OFFERED = PATH_CUSTOM_TOKENS + CustomTokens.PATH_IDS_ACCOUNT_OFFERED;
    const string PATH_CUSTOM_TOKENS_UNDO = "$." + NAME_FIELD_ACCOUNT + "." + nameof(Account.CustomTokens) + ".";
    const string PATH_IDS_HELD_UNDO = PATH_CUSTOM_TOKENS_UNDO + CustomTokens.PATH_IDS_CUSTOM_TOKEN;
    const string PATH_IDS_OFFERED_UNDO = PATH_CUSTOM_TOKENS_UNDO + CustomTokens.PATH_IDS_CUSTOM_TOKEN_OFFERED;
    const string NAME_FIELD_COUNTS = "counts";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_IS_SWEEP = "isSweep";
    const int SHIFT_INDEX_SEGMENT = 16 - COUNT_BITS_INDEX_SEGMENT;
    const int COUNT_ENTRIES_ABOVE_AVERAGE_MAX = 1000;
    const int PERCENT_ENTRIES_ABOVE_AVERAGE_MAX = 25;

    internal static readonly Comparer<byte[]> ComparerID = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

    LiteDatabase LiteDatabase;
    Segment[] Segments;
    DatabaseAtomicSwaps AtomicSwaps;
    internal DatabaseDeletions Deletions = new();
    ILiteCollection<Account> AccountsStored;
    ILiteCollection<BsonDocument> UndoStored;
    ILiteCollection<BsonDocument> BlockAppliedLastStored;
    ILiteCollection<BsonDocument> HeightInstalledStored;
    ILiteCollection<BsonDocument> CountsEntriesPerSegmentStored;
    HashSet<int> IndicesSegmentTouched = new();
    int[] CountsEntriesPerSegment;
    long CountEntriesMax;
    List<(byte[] iDAccount, byte[] iDCustomToken, long value, bool isRelease)> CreditsNext;
    Dictionary<byte[], decimal> CirculationsByIDCustomToken = new(new EqualityComparerByteArray());


    internal void Load(LiteDatabase storage, DatabaseAtomicSwaps atomicSwaps)
    {
      LiteDatabase = storage;
      AtomicSwaps = atomicSwaps;
      AccountsStored = LiteDatabase.GetCollection<Account>(NAME_COLLECTION);
      UndoStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_UNDO);
      BlockAppliedLastStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      HeightInstalledStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_HEIGHT_INSTALLED);
      CountsEntriesPerSegmentStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_COUNTS);

      if (BlockAppliedLastStored.FindById(0) != null)
        OpenAccounts();
      else
        Drop();
    }

    void OpenAccounts()
    {
      AtomicSwaps.Open(LiteDatabase);
      Deletions.Open(LiteDatabase);
      AccountsStored.EnsureIndex(nameof(PATH_NAMES_ISSUED), PATH_NAMES_ISSUED);
      AccountsStored.EnsureIndex(nameof(PATH_IDS_CUSTOM_TOKEN_ISSUED), PATH_IDS_CUSTOM_TOKEN_ISSUED);
      AccountsStored.EnsureIndex(nameof(CustomTokens), PATH_IDS_CUSTOM_TOKEN_HELD);
      AccountsStored.EnsureIndex(nameof(PATH_IDS_CUSTOM_TOKEN_OFFERED), PATH_IDS_CUSTOM_TOKEN_OFFERED);
      AccountsStored.EnsureIndex(nameof(PATH_IDS_ACCOUNT_OFFERED), PATH_IDS_ACCOUNT_OFFERED);
      UndoStored.EnsureIndex(NAME_FIELD_HEIGHT);
      UndoStored.EnsureIndex(PATH_ID_ACCOUNT_UNDO);
      UndoStored.EnsureIndex(nameof(PATH_IDS_HELD_UNDO), PATH_IDS_HELD_UNDO);
      UndoStored.EnsureIndex(nameof(PATH_IDS_OFFERED_UNDO), PATH_IDS_OFFERED_UNDO);

      Segments = new Segment[COUNT_SEGMENTS];

      for (int i = 0; i < COUNT_SEGMENTS; i += 1)
        Segments[i] = new Segment(LiteDatabase, i);
    }

    internal void Drop()
    {
      LiteDatabase.DropCollection(NAME_COLLECTION);
      LiteDatabase.DropCollection(DatabaseAtomicSwaps.NAME_COLLECTION);
      LiteDatabase.DropCollection(DatabaseDeletions.NAME_COLLECTION);
      LiteDatabase.DropCollection(NAME_COLLECTION_UNDO);
      LiteDatabase.DropCollection(NAME_COLLECTION_BLOCK_APPLIED_LAST);
      LiteDatabase.DropCollection(NAME_COLLECTION_HEIGHT_INSTALLED);
      LiteDatabase.DropCollection(NAME_COLLECTION_COUNTS);
      Segments = null;
    }

    void LoadCountsEntriesPerSegment()
    {
      CountsEntriesPerSegment = CountsEntriesPerSegmentStored.FindById(0) is BsonDocument document
        ? MemoryMarshal.Cast<byte, int>(document[NAME_FIELD_COUNTS].AsBinary).ToArray()
        : new int[COUNT_SEGMENTS];
    }

    void StoreCountsEntriesPerSegment()
    {
      CountsEntriesPerSegmentStored.Upsert(new BsonDocument
      {
        [NAME_FIELD_ID] = 0,
        [NAME_FIELD_COUNTS] = MemoryMarshal.AsBytes(CountsEntriesPerSegment.AsSpan()).ToArray()
      });
    }

    internal int GetHeightBlockAppliedLast()
    {
      return BlockAppliedLastStored.FindById(0)?[NAME_FIELD_HEIGHT].AsInt32 ?? 0;
    }

    void SetBlockAppliedLast(int height, byte[] hashBlock)
    {
      CreditsNext = null;
      CirculationsByIDCustomToken.Clear();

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

      CountsEntriesPerSegment = new int[COUNT_SEGMENTS];

      for (int i = 0; i < sweeps.Count; i += 1)
        CountsEntriesPerSegment[i] = Segments[i].Install(sweeps[i].segment);

      StoreCountsEntriesPerSegment();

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

        InsertTXs(loadBlock(headerReplayed), i => height > sweeps[i].header.Height, isCheckedAcrossAccounts: false);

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

      foreach ((_, byte[] iDCustomToken, long value, bool isRelease) in GetCreditsNext().Where(c => c.iDAccount.IsAllBytesEqual(iDAccount)))
      {
        if (iDCustomToken != null)
        {
          account?.CustomTokens.TryReceive(iDCustomToken, value, isAccepted: isRelease);
          continue;
        }

        account ??= new()
        {
          ID = iDAccount,
          HeightAccountCreated = GetHeightBlockAppliedLast() + 1
        };

        account.Balance += value;
      }

      return account;
    }

    (byte[] iDAccount, Issuance issuance)? FindIssuanceByName(byte[] bytesName)
    {
      return AccountsStored.FindOne(Query.Any().EQ(PATH_NAMES_ISSUED, bytesName)) is Account account
        ? (account.ID, account.CustomTokens.Issuances.Find(i => i.BytesName.IsAllBytesEqual(bytesName)))
        : null;
    }

    internal (byte[] iDAccount, Issuance issuance)? LoadIssuanceNextByName(byte[] bytesName)
    {
      return FindIssuanceByName(bytesName) is (byte[] iDAccount, Issuance issuance) && LoadAccountSwept(iDAccount) != null
        ? (iDAccount, issuance)
        : null;
    }

    internal (byte[] iDAccount, Issuance issuance)? LoadIssuanceNextByIDCustomToken(byte[] iDCustomToken)
    {
      return AccountsStored.FindOne(Query.Any().EQ(PATH_IDS_CUSTOM_TOKEN_ISSUED, iDCustomToken)) is Account account && LoadAccountSwept(account.ID) != null
        ? (account.ID, account.CustomTokens.Issuances.Find(i => i.IDCustomToken.IsAllBytesEqual(iDCustomToken)))
        : null;
    }

    internal Account LoadAccountSwept(byte[] iDAccount)
    {
      Account account = Segments[GetIndexSegment(iDAccount)].LoadAccount(iDAccount, GetHeightBlockAppliedLast() + 1);

      return account?.Balance > 0 ? account : null;
    }

    internal (long rentCharged, int heightSweepNext, long rentSweepNext) GetRent(byte[] iDAccount)
    {
      return Segments[GetIndexSegment(iDAccount)].GetRent(iDAccount, GetHeightBlockAppliedLast());
    }

    internal decimal GetCirculation(byte[] iDCustomToken)
    {
      if (!CirculationsByIDCustomToken.TryGetValue(iDCustomToken, out decimal circulation))
      {
        byte[] iDAccountIssuing = AccountsStored.FindOne(Query.Any().EQ(PATH_IDS_CUSTOM_TOKEN_ISSUED, iDCustomToken))?.ID;

        circulation = AccountsStored.Find(Query.Any().EQ(PATH_IDS_CUSTOM_TOKEN_HELD, iDCustomToken)).Where(a => !a.CustomTokens.IsIssuing(iDCustomToken)).Sum(a => (decimal)a.CustomTokens.GetBalance(iDCustomToken))
          + AccountsStored.Find(Query.Any().EQ(PATH_IDS_CUSTOM_TOKEN_OFFERED, iDCustomToken)).Where(a => !a.CustomTokens.IsIssuing(iDCustomToken)).Sum(a => a.CustomTokens.GetAmountOffered(iDCustomToken))
          + AtomicSwaps.SumUnfinished(iDCustomToken, iDAccountIssuing, GetHeightBlockAppliedLast());

        CirculationsByIDCustomToken.Add(iDCustomToken, circulation);
      }

      return circulation;
    }

    internal List<(byte[] iDAccount, byte[] iDCustomToken, long amount)> LoadOffersReceived(byte[] iDAccount)
    {
      return AccountsStored.Find(Query.Any().EQ(PATH_IDS_ACCOUNT_OFFERED, iDAccount))
        .ToList()
        .Where(a => LoadAccountSwept(a.ID) != null)
        .SelectMany(a => a.CustomTokens.EnumerateOffers(iDAccount).Select(o => (a.ID, o.iDCustomToken, o.amount)))
        .ToList();
    }

    internal (List<(int height, byte[] iDAccount, long amount)> accountsExpired, int heightCompleteFrom) LoadAccountsExpired(byte[] iDCustomToken)
    {
      List<(int height, byte[] iDAccount, long amount)> accountsExpired = UndoStored.Find(Query.Any().EQ(PATH_IDS_HELD_UNDO, iDCustomToken))
        .Concat(UndoStored.Find(Query.Any().EQ(PATH_IDS_OFFERED_UNDO, iDCustomToken)))
        .Where(d => d[NAME_FIELD_IS_SWEEP].AsBoolean)
        .DistinctBy(d => d[NAME_FIELD_ID])
        .Select(d => (height: d[NAME_FIELD_HEIGHT].AsInt32, account: LiteDatabase.Mapper.ToObject<Account>(d[NAME_FIELD_ACCOUNT].AsDocument)))
        .Where(e => !e.account.CustomTokens.IsIssuing(iDCustomToken))
        .Select(e => (e.height, e.account.ID, amount: e.account.CustomTokens.GetAmountHeldAndOffered(iDCustomToken)))
        .Where(e => e.amount > 0)
        .OrderBy(e => e.height)
        .ToList();

      int heightUndoOldest = UndoStored.Query().OrderBy(NAME_FIELD_HEIGHT).FirstOrDefault()?[NAME_FIELD_HEIGHT].AsInt32 ?? 0;

      return (accountsExpired, Math.Max(heightUndoOldest, GetHeightInstalled() + 1));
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
      long rent = InsertTXs(block, i => true, isCheckedAcrossAccounts: true);
      VerifyCoinbase(block, rent);
      VerifyHashAccounts((HeaderBToken)block.Header);
    }

    internal List<(byte[] iDAccount, byte[] iDCustomToken, long value, bool isRelease)> GetCreditsNext()
    {
      if (!Exists())
        return [];

      return CreditsNext ??= AtomicSwaps.ComputeCredits(GetHeightBlockAppliedLast() + 1);
    }

    internal long LoadRentSweep(int height)
    {
      return Segments[height % COUNT_SEGMENTS].ComputeSweep(height).rent;
    }

    long InsertTXs(Block block, Func<int, bool> isSegmentApplied, bool isCheckedAcrossAccounts)
    {
      IndicesSegmentTouched.Clear();

      int height = block.Header.Height;

      SetBlockAppliedLast(height, block.Header.Hash);
      LoadCountsEntriesPerSegment();

      int indexSegmentSweep = height % COUNT_SEGMENTS;
      long rent = 0;

      if (isSegmentApplied(indexSegmentSweep))
      {
        (int countEntriesSwept, rent) = GetSegmentWritable(indexSegmentSweep).Sweep(height);
        CountsEntriesPerSegment[indexSegmentSweep] -= countEntriesSwept;
      }

      CountEntriesMax = isCheckedAcrossAccounts ? ComputeCountEntriesMax(CountsEntriesPerSegment) : long.MaxValue;

      foreach ((byte[] iDAccount, byte[] iDCustomToken, long value, bool isRelease) in AtomicSwaps.ComputeCredits(height).Where(c => isSegmentApplied(GetIndexSegment(c.iDAccount))))
        if (iDCustomToken == null)
          ChangeBalance(iDAccount, height, value, isLimitChecked: false);
        else if (Segments[GetIndexSegment(iDAccount)].LoadAccount(iDAccount, height) is Account account)
        {
          int countEntriesBefore = account.GetCountEntries();

          if (account.CustomTokens.TryReceive(iDCustomToken, value, isAccepted: isRelease))
          {
            ChangeCountEntries(iDAccount, account.GetCountEntries() - countEntriesBefore, isLimitChecked: false);
            WriteAccount(account, height);
          }
        }

      CustomTokensPrecedence customTokensPrecedence = new(block.TXs);
      List<TXOutputCustomTokenDeletion> tXOutputsDeletion = block.TXs.Cast<TXBToken>().SelectMany(customTokensPrecedence.EnumerateDeletionsEffective).ToList();

      foreach (TXOutputCustomTokenDeletion tXOutput in tXOutputsDeletion)
        if (isSegmentApplied(GetIndexSegment(tXOutput.IDAccountOrAtomicSwap))
          && Segments[GetIndexSegment(tXOutput.IDAccountOrAtomicSwap)].LoadAccount(tXOutput.IDAccountOrAtomicSwap, height) is Account account)
        {
          int countEntriesBefore = account.GetCountEntries();

          if (account.CustomTokens.TryDelete(tXOutput.IDCustomToken) is long amount and > 0)
          {
            ChangeCountEntries(account.ID, account.GetCountEntries() - countEntriesBefore, isLimitChecked: false);
            WriteAccount(account, height);
            Deletions.Insert(tXOutput, amount, height);
          }
        }

      AtomicSwaps.DeleteCustomTokens(tXOutputsDeletion, height);

      for (int i = 0; i < block.TXs.Count; i += 1)
      {
        TXBToken tX = (TXBToken)block.TXs[i];
        bool isTransferYielding = customTokensPrecedence.IsTransferYielding(tX);
        bool isSourceIssuing = false;

        if (!tX.IsHeightValid(height))
          throw new ProtocolException($"TX {tX.Hash.ToHexString()} with LockTime {tX.LockTime} is invalid at height {height}, by its LockTime or by an expired acceptance of the receiver.");

        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0 && isSegmentApplied(GetIndexSegment(tXOutputP2PKH.IDAccount)))
            ChangeBalance(tXOutputP2PKH.IDAccount, height, tXOutputP2PKH.Value, isLimitChecked: true);
          else if (tXOutput is TXOutputAtomicSwap tXOutputAtomicSwap && (tXOutputAtomicSwap.IDCustomToken == null || !isTransferYielding))
            AtomicSwaps.Insert(tXOutputAtomicSwap, tX.IDAccountSource, block.Header);

        if (i > 0 && isSegmentApplied(GetIndexSegment(tX.IDAccountSource)))
        {
          Account accountSource = Segments[GetIndexSegment(tX.IDAccountSource)].LoadAccount(tX.IDAccountSource, height)
            ?? throw new ProtocolException($"Account {tX.IDAccountSource.ToHexString()} not found in database.");

          if (isCheckedAcrossAccounts
            && !customTokensPrecedence.IsCreationYielding(tX)
            && tX.GetIssuanceCreated() is Issuance issuance
            && FindIssuanceByName(issuance.BytesName) is (byte[] iDAccountHolding, _))
            throw new ProtocolException($"TX {tX.Hash.ToHexString()} registers the name {issuance.GetName()}, which account {iDAccountHolding.BinaryToBase58Check()} holds.");

          int countEntriesBefore = accountSource.GetCountEntries();

          isSourceIssuing = tX.GetOutputCustomToken() is TXOutputCustomToken tXOutputSent && accountSource.CustomTokens.IsIssuing(tXOutputSent.IDCustomToken);
          accountSource.SpendTX(tX, customTokensPrecedence);
          ChangeCountEntries(tX.IDAccountSource, accountSource.GetCountEntries() - countEntriesBefore, isLimitChecked: true);
          WriteAccount(accountSource, height);
        }

        if (!isTransferYielding
          && tX.GetOutputCustomToken() is TXOutputCustomToken tXOutputCustomToken
          && isSegmentApplied(GetIndexSegment(tXOutputCustomToken.IDAccount)))
        {
          Account accountReceiving = Segments[GetIndexSegment(tXOutputCustomToken.IDAccount)].LoadAccount(tXOutputCustomToken.IDAccount, height)
            ?? throw new ProtocolException($"Account {tXOutputCustomToken.IDAccount.ToHexString()} receiving custom tokens not found in database.");

          accountReceiving.CustomTokens.VerifyReceive(tXOutputCustomToken);

          if (isCheckedAcrossAccounts)
            accountReceiving.CustomTokens.VerifyTransfer(tXOutputCustomToken, isSourceIssuing);

          int countEntriesBefore = accountReceiving.GetCountEntries();

          accountReceiving.CustomTokens.TryReceive(tXOutputCustomToken.IDCustomToken, tXOutputCustomToken.Amount, isAccepted: tXOutputCustomToken.KeyPublicReceive != null);
          ChangeCountEntries(accountReceiving.ID, accountReceiving.GetCountEntries() - countEntriesBefore, isLimitChecked: true);
          WriteAccount(accountReceiving, height);
        }

        foreach (TXOutputCustomTokenAcceptance tXOutput in tX.EnumerateAcceptancesOffer())
          if (!customTokensPrecedence.IsAcceptanceYielding(tX, tXOutput) && isSegmentApplied(GetIndexSegment(tXOutput.IDAccountOffering)))
          {
            Account accountOffering = Segments[GetIndexSegment(tXOutput.IDAccountOffering)].LoadAccount(tXOutput.IDAccountOffering, height)
              ?? throw new ProtocolException($"Account {tXOutput.IDAccountOffering.ToHexString()} offering custom tokens not found in database.");

            int countEntriesBefore = accountOffering.GetCountEntries();

            accountOffering.CustomTokens.SpendOffer(tXOutput.IDCustomToken, tX.IDAccountSource, tXOutput.Amount);
            ChangeCountEntries(accountOffering.ID, accountOffering.GetCountEntries() - countEntriesBefore, isLimitChecked: false);
            WriteAccount(accountOffering, height);
          }
      }

      foreach (int indexSegment in IndicesSegmentTouched)
        CountsEntriesPerSegment[indexSegment] -= Segments[indexSegment].FinishBlock(height);

      StoreCountsEntriesPerSegment();

      int heightPrune = height - COUNT_MAX_BLOCKS_STORED + 1;

      UndoStored.DeleteMany(Query.LT(NAME_FIELD_HEIGHT, heightPrune));
      AtomicSwaps.Prune(heightPrune);
      Deletions.Prune(heightPrune);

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

      LoadCountsEntriesPerSegment();

      foreach (IGrouping<int, BsonDocument> documentsUndo in documentsUndoPerSegment)
        CountsEntriesPerSegment[documentsUndo.Key] += Segments[documentsUndo.Key].RollBack(documentsUndo);

      StoreCountsEntriesPerSegment();

      UndoStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));
      AtomicSwaps.RollBack(height);
      Deletions.RollBack(height);

      SetBlockAppliedLast(height - 1, header.HashPrevious);
    }

    void ChangeBalance(byte[] iDAccount, int height, long valueChange, bool isLimitChecked)
    {
      Account account = Segments[GetIndexSegment(iDAccount)].LoadAccount(iDAccount, height);

      if (account == null)
      {
        ChangeCountEntries(iDAccount, 1, isLimitChecked);

        account = new()
        {
          ID = iDAccount,
          HeightAccountCreated = height
        };
      }

      account.Balance += valueChange;
      WriteAccount(account, height);
    }

    void ChangeCountEntries(byte[] iDAccount, int countEntriesChange, bool isLimitChecked)
    {
      int indexSegment = GetIndexSegment(iDAccount);

      CountsEntriesPerSegment[indexSegment] += countEntriesChange;

      if (isLimitChecked && countEntriesChange > 0 && CountsEntriesPerSegment[indexSegment] > CountEntriesMax)
        throw new ProtocolException($"Account {iDAccount.ToHexString()} exceeds the limit of {CountEntriesMax} entries in segment {indexSegment}.");
    }

    internal byte[] ComputeHash(Block block)
    {
      LiteDatabase.BeginTrans();

      try
      {
        InsertTXs(block, i => true, isCheckedAcrossAccounts: true);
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

    static long ComputeCountEntriesMax(int[] countsEntries)
    {
      long countEntriesTotal = countsEntries.Sum(c => (long)c);

      return Math.Max(
        countEntriesTotal * (100 + PERCENT_ENTRIES_ABOVE_AVERAGE_MAX) / (100 * COUNT_SEGMENTS),
        countEntriesTotal / COUNT_SEGMENTS + COUNT_ENTRIES_ABOVE_AVERAGE_MAX);
    }

    internal (int[] countsEntries, long countEntriesMax) LoadCountsEntriesPerSegmentNext()
    {
      int heightNext = GetHeightBlockAppliedLast() + 1;

      LoadCountsEntriesPerSegment();

      CountsEntriesPerSegment[heightNext % COUNT_SEGMENTS] -= Segments[heightNext % COUNT_SEGMENTS].ComputeSweep(heightNext).countEntriesSwept;

      long countEntriesMax = ComputeCountEntriesMax(CountsEntriesPerSegment);

      foreach (byte[] iDAccount in GetCreditsNext().Select(c => c.iDAccount).Distinct(new EqualityComparerByteArray()))
        CountsEntriesPerSegment[GetIndexSegment(iDAccount)] += (LoadAccountNext(iDAccount)?.GetCountEntries() ?? 0) - (LoadAccountSwept(iDAccount)?.GetCountEntries() ?? 0);

      return (CountsEntriesPerSegment, countEntriesMax);
    }
  }
}
