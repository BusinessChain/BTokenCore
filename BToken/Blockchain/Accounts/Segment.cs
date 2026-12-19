using LiteDB;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  partial class DatabaseAccounts
  {
    class Segment
    {
      const long RENT_PER_BYTE = 1;

      ILiteCollection<Account> AccountsStored;
      ILiteCollection<BsonDocument> UndoStored;
      BsonMapper Mapper;
      int Index;
      Dictionary<byte[], Account> AccountsUndo = new(new EqualityComparerByteArray());
      List<Account> AccountsSwept = new();


      internal Segment(LiteDatabase liteDatabase, int index)
      {
        AccountsStored = liteDatabase.GetCollection<Account>(NAME_COLLECTION);
        UndoStored = liteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_UNDO);
        Mapper = liteDatabase.Mapper;
        Index = index;
      }

      IEnumerable<Account> LoadAccounts()
      {
        return AccountsStored.Query()
          .Where(QueryRange(NAME_FIELD_ID))
          .OrderBy(NAME_FIELD_ID)
          .ToEnumerable();
      }

      long GetOffsetRent(int lengthAccount, int height)
      {
        return RENT_PER_BYTE * lengthAccount * ((height + COUNT_SEGMENTS - Index) / COUNT_SEGMENTS);
      }

      (List<Account> accountsSwept, long rent) LoadSweep(int height)
      {
        List<Account> accountsSwept = new();
        long rent = 0;

        foreach (Account account in LoadAccounts())
        {
          long offsetRent = GetOffsetRent(account.GetLength(), height);

          rent += RENT_PER_BYTE * account.GetLength();

          if (account.Balance <= offsetRent)
          {
            accountsSwept.Add(account);
            rent += account.Balance - offsetRent;
          }
        }

        return (accountsSwept, rent);
      }

      internal (int countEntriesSwept, long rent) ComputeSweep(int height)
      {
        (List<Account> accountsSwept, long rent) = LoadSweep(height);
        return (accountsSwept.Sum(a => a.GetCountEntries()), rent);
      }

      internal (int countEntriesSwept, long rent) Sweep(int height)
      {
        (AccountsSwept, long rent) = LoadSweep(height);

        foreach (Account account in AccountsSwept)
          AccountsStored.Delete(account.ID);

        return (AccountsSwept.Sum(a => a.GetCountEntries()), rent);
      }

      internal Account LoadAccount(byte[] iDAccount, int height)
      {
        Account account = AccountsStored.FindById(iDAccount);

        if (account != null)
          account.Balance -= GetOffsetRent(account.GetLength(), height);

        return account;
      }

      internal (long rentCharged, int heightSweepNext, long rentSweepNext) GetRent(byte[] iDAccount, int height)
      {
        int heightSweepNext = height + 1 + ((Index - height - 1) % COUNT_SEGMENTS + COUNT_SEGMENTS) % COUNT_SEGMENTS;

        if (LoadAccount(iDAccount, height) is not Account account)
          return (0, heightSweepNext, 0);

        return (
          GetOffsetRent(Account.LENGTH_ACCOUNT, height) - GetOffsetRent(Account.LENGTH_ACCOUNT, account.HeightAccountCreated),
          heightSweepNext,
          Math.Min(RENT_PER_BYTE * account.GetLength(), account.Balance));
      }

      internal void WriteAccount(Account account, int height)
      {
        if (!AccountsUndo.ContainsKey(account.ID))
          AccountsUndo.Add(account.ID, AccountsStored.FindById(account.ID) ?? new Account { ID = account.ID });

        AccountsStored.Upsert(new Account
        {
          ID = account.ID,
          HeightAccountCreated = account.HeightAccountCreated,
          Nonce = account.Nonce,
          Balance = account.Balance + GetOffsetRent(account.GetLength(), height),
          CustomTokens = account.CustomTokens,
          Name = account.CustomTokens.GetName()
        });
      }

      internal void ClearUndo()
      {
        AccountsUndo.Clear();
        AccountsSwept.Clear();
      }

      internal int FinishBlock(int height)
      {
        int countEntriesDeleted = 0;

        foreach (byte[] iD in AccountsUndo.Keys)
        {
          Account account = LoadAccount(iD, height);

          if (account.Balance == 0)
          {
            AccountsStored.Delete(iD);
            countEntriesDeleted += account.GetCountEntries();
          }
        }

        UndoStored.InsertBulk(
          AccountsUndo.Values.Select(a => CreateDocumentUndo(a, height, isSweep: false))
          .Concat(AccountsSwept.Select(a => CreateDocumentUndo(a, height, isSweep: true))));

        return countEntriesDeleted;
      }

      BsonDocument CreateDocumentUndo(Account account, int height, bool isSweep)
      {
        return new BsonDocument
        {
          [NAME_FIELD_HEIGHT] = height,
          [NAME_FIELD_IS_SWEEP] = isSweep,
          [NAME_FIELD_ACCOUNT] = Mapper.ToDocument(account)
        };
      }

      IEnumerable<Account> LoadAccountsUndo(IEnumerable<BsonDocument> documentsUndo)
      {
        return documentsUndo.Select(d => Mapper.ToObject<Account>(d[NAME_FIELD_ACCOUNT].AsDocument));
      }

      internal int RollBack(IEnumerable<BsonDocument> documentsUndo)
      {
        int changeCountEntries = 0;

        foreach (Account account in LoadAccountsUndo(documentsUndo))
        {
          changeCountEntries -= AccountsStored.FindById(account.ID)?.GetCountEntries() ?? 0;

          if (account.Balance > 0)
          {
            changeCountEntries += account.GetCountEntries();
            AccountsStored.Upsert(account);
          }
          else
            AccountsStored.Delete(account.ID);
        }

        return changeCountEntries;
      }

      BsonExpression QueryRange(string pathID)
      {
        byte[] iDFirst = new byte[Crypto.LENGTH_HASH160];
        byte[] iDLast = Enumerable.Repeat((byte)0xFF, Crypto.LENGTH_HASH160).ToArray();

        int prefixFirst = Index << SHIFT_INDEX_SEGMENT;
        int prefixLast = prefixFirst | (1 << SHIFT_INDEX_SEGMENT) - 1;

        iDFirst[0] = (byte)(prefixFirst >> 8);
        iDFirst[1] = (byte)prefixFirst;
        iDLast[0] = (byte)(prefixLast >> 8);
        iDLast[1] = (byte)prefixLast;

        return Query.Between(pathID, iDFirst, iDLast);
      }

      internal byte[] ComputeHash()
      {
        return SHA256.HashData(SerializeSegment(LoadAccounts()));
      }

      internal byte[] SerializeAtHeight(int height)
      {
        IEnumerable<BsonDocument> documentsUndo = UndoStored.Query()
          .Where(QueryRange(PATH_ID_ACCOUNT_UNDO))
          .Where(Query.GT(NAME_FIELD_HEIGHT, height))
          .ToEnumerable()
          .OrderByDescending(d => d[NAME_FIELD_HEIGHT].AsInt32)
          .ThenBy(d => d[NAME_FIELD_IS_SWEEP].AsBoolean);

        return SerializeSegment(LoadAccountsAtHeight(documentsUndo));
      }

      IEnumerable<Account> LoadAccountsAtHeight(IEnumerable<BsonDocument> documentsUndo)
      {
        Dictionary<byte[], Account> accountsAtHeight = new(new EqualityComparerByteArray());

        foreach (Account account in LoadAccountsUndo(documentsUndo))
          accountsAtHeight[account.ID] = account;

        List<Account> accountsUndoExisting = accountsAtHeight.Values
          .Where(a => a.Balance > 0)
          .OrderBy(a => a.ID, ComparerID)
          .ToList();

        int i = 0;

        foreach (Account account in LoadAccounts().Where(a => !accountsAtHeight.ContainsKey(a.ID)))
        {
          for (; i < accountsUndoExisting.Count && ComparerID.Compare(accountsUndoExisting[i].ID, account.ID) < 0; i += 1)
            yield return accountsUndoExisting[i];

          yield return account;
        }

        for (; i < accountsUndoExisting.Count; i += 1)
          yield return accountsUndoExisting[i];
      }

      internal static byte[] SerializeSegment(IEnumerable<Account> accounts)
      {
        List<byte> bytes = new();
        int countAccounts = 0;

        foreach (Account account in accounts)
        {
          bytes.AddRange(account.ID);
          bytes.AddRange(BitConverter.GetBytes(account.HeightAccountCreated));
          bytes.AddRange(BitConverter.GetBytes(account.Nonce));
          bytes.AddRange(BitConverter.GetBytes(account.Balance));
          bytes.AddRange(account.CustomTokens.Serialize());

          countAccounts += 1;
        }

        return [.. VarInt.GetBytes(countAccounts), .. bytes];
      }

      internal int Install(byte[] segment)
      {
        List<Account> accounts = ParseSegment(segment);

        foreach (Account account in accounts)
          account.Name = account.CustomTokens.GetName();

        AccountsStored.InsertBulk(accounts);
        return accounts.Sum(a => a.GetCountEntries());
      }

      internal static bool IsSegmentValid(byte[] segment, int indexSegment)
      {
        List<Account> accounts;

        try
        {
          accounts = ParseSegment(segment);
        }
        catch (Exception)
        {
          return false;
        }

        for (int i = 0; i < accounts.Count; i += 1)
          if (GetIndexSegment(accounts[i].ID) != indexSegment || i > 0 && ComparerID.Compare(accounts[i - 1].ID, accounts[i].ID) >= 0)
            return false;

        return true;
      }

      static List<Account> ParseSegment(byte[] segment)
      {
        int index = 0;

        int countAccounts = VarInt.GetInt(segment, ref index);

        List<Account> accounts = new();

        for (int i = 0; i < countAccounts; i += 1)
          accounts.Add(new()
          {
            ID = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            HeightAccountCreated = segment.Read<int>(ref index),
            Nonce = segment.Read<int>(ref index),
            Balance = segment.Read<long>(ref index),
            CustomTokens = CustomTokens.Parse(segment, ref index)
          });

        if (index != segment.Length)
          throw new ProtocolException($"Length {segment.Length} of DB does not match its {countAccounts} accounts.");

        return accounts;
      }
    }
  }
}
