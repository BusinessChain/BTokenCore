using LiteDB;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  partial class DatabaseAccounts
  {
    partial class Segment
    {
      const long RENT_PER_BYTE = 1;
      const long RENT_SWEEP = RENT_PER_BYTE * Account.LENGTH_ACCOUNT;

      static readonly Comparer<byte[]> ComparerID = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

      Records<Account> Accounts;
      Records<AtomicSwap> AtomicSwaps;
      ILiteCollection<BsonDocument> UndoStored;
      BsonMapper Mapper;
      int Index;
      List<Account> AccountsSwept = new();


      internal Segment(LiteDatabase liteDatabase, int index)
      {
        Accounts = new(this, liteDatabase.GetCollection<Account>(NAME_COLLECTION), NAME_FIELD_ACCOUNT, a => a.ID, a => a.Balance, iD => new Account { ID = iD });
        AtomicSwaps = new(this, liteDatabase.GetCollection<AtomicSwap>(NAME_COLLECTION_ATOMIC_SWAPS), NAME_FIELD_ATOMIC_SWAP, s => s.ID, s => s.Value, iD => new AtomicSwap { ID = iD });
        UndoStored = liteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_UNDO);
        Mapper = liteDatabase.Mapper;
        Index = index;
      }

      long GetOffsetRent(int height)
      {
        return RENT_SWEEP * ((height + COUNT_SEGMENTS - Index) / COUNT_SEGMENTS);
      }

      (List<Account> accountsSwept, long rent) LoadSweep(int height)
      {
        long offsetRent = GetOffsetRent(height);

        List<Account> accountsSwept = new();
        long rent = 0;

        foreach (Account account in Accounts.LoadSorted())
          if (account.Balance <= offsetRent)
          {
            accountsSwept.Add(account);
            rent += account.Balance - offsetRent + RENT_SWEEP;
          }
          else
            rent += RENT_SWEEP;

        return (accountsSwept, rent);
      }

      internal (int countAccountsSwept, long rent) ComputeSweep(int height)
      {
        (List<Account> accountsSwept, long rent) = LoadSweep(height);
        return (accountsSwept.Count, rent);
      }

      internal (int countAccountsSwept, long rent) Sweep(int height)
      {
        (AccountsSwept, long rent) = LoadSweep(height);

        foreach (Account account in AccountsSwept)
          Accounts.Stored.Delete(account.ID);

        return (AccountsSwept.Count, rent);
      }

      internal Account LoadAccount(byte[] iDAccount, int height)
      {
        Account account = Accounts.Stored.FindById(iDAccount);

        if (account != null)
          account.Balance -= GetOffsetRent(height);

        return account;
      }

      internal (long rentCharged, int heightSweepNext, long rentSweepNext) GetRent(byte[] iDAccount, int height)
      {
        int heightSweepNext = height + 1 + ((Index - height - 1) % COUNT_SEGMENTS + COUNT_SEGMENTS) % COUNT_SEGMENTS;

        if (LoadAccount(iDAccount, height) is not Account account)
          return (0, heightSweepNext, 0);

        return (
          GetOffsetRent(height) - GetOffsetRent(account.HeightAccountCreated),
          heightSweepNext,
          Math.Min(RENT_SWEEP, account.Balance));
      }

      internal void WriteAccount(Account account, int height)
      {
        Accounts.Write(new Account
        {
          ID = account.ID,
          HeightAccountCreated = account.HeightAccountCreated,
          Nonce = account.Nonce,
          Balance = account.Balance + GetOffsetRent(height)
        });
      }

      internal void CreateAtomicSwap(TXOutputAtomicSwap tXOutputAtomicSwap)
      {
        AtomicSwaps.Create(new AtomicSwap
        {
          ID = tXOutputAtomicSwap.IDAtomicSwap,
          Value = tXOutputAtomicSwap.Value,
          AmountBitcoin = tXOutputAtomicSwap.AmountBitcoin,
          IDAccountBitcoin = tXOutputAtomicSwap.IDAccountBitcoin,
          HeightRefund = tXOutputAtomicSwap.HeightRefund,
          IDAccountRefund = tXOutputAtomicSwap.IDAccountRefund,
          Depth = tXOutputAtomicSwap.Depth,
          DeadlinePayment = tXOutputAtomicSwap.DeadlinePayment,
          IDAccountReceive = new byte[Crypto.LENGTH_HASH160]
        });
      }

      internal void ApplyNote(TXOutputNote note, int height)
      {
        AtomicSwap atomicSwap = AtomicSwaps.Stored.FindById(note.IDAtomicSwap)
          ?? throw new ProtocolException($"Atomic swap {note.IDAtomicSwap.ToHexString()} of note not found.");

        bool isReserved = atomicSwap.HeightReservation > 0;

        if (note.Kind == TXOutputNote.KIND_RESERVATION && !isReserved)
        {
          atomicSwap.IDAccountReceive = note.IDAccount;
          atomicSwap.HeightReservation = height;
          AtomicSwaps.Write(atomicSwap);
        }
        else if (note.Kind == TXOutputNote.KIND_LAPSE && isReserved)
        {
          atomicSwap.IDAccountReceive = new byte[Crypto.LENGTH_HASH160];
          atomicSwap.HeightReservation = 0;
          AtomicSwaps.Write(atomicSwap);
        }
        else if (atomicSwap.Value == note.Amount
          && (note.Kind == TXOutputNote.KIND_RELEASE && atomicSwap.IDAccountReceive.IsAllBytesEqual(note.IDAccount)
          || note.Kind == TXOutputNote.KIND_REFUND && atomicSwap.IDAccountRefund.IsAllBytesEqual(note.IDAccount)))
          AtomicSwaps.Delete(atomicSwap.ID);
        else
          throw new ProtocolException($"Note of kind {note.Kind} does not match atomic swap {note.IDAtomicSwap.ToHexString()}.");
      }

      internal void ClearUndo()
      {
        Accounts.Undo.Clear();
        AtomicSwaps.Undo.Clear();
        AccountsSwept.Clear();
      }

      internal int FinishBlock(int height)
      {
        int countAccountsDeleted = 0;

        foreach (byte[] iD in Accounts.Undo.Keys)
          if (LoadAccount(iD, height).Balance == 0)
          {
            Accounts.Stored.Delete(iD);
            countAccountsDeleted += 1;
          }

        UndoStored.InsertBulk(
          Accounts.Undo.Values.Select(a => Accounts.CreateDocumentUndo(a, height, isSweep: false))
          .Concat(AccountsSwept.Select(a => Accounts.CreateDocumentUndo(a, height, isSweep: true)))
          .Concat(AtomicSwaps.Undo.Values.Select(s => AtomicSwaps.CreateDocumentUndo(s, height, isSweep: false))));

        return countAccountsDeleted;
      }

      internal int RollBack(IEnumerable<BsonDocument> documentsUndo)
      {
        return Accounts.RollBack(documentsUndo) + AtomicSwaps.RollBack(documentsUndo);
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
        return SHA256.HashData(SerializeSegment(Accounts.LoadSorted(), AtomicSwaps.LoadSorted()));
      }

      internal byte[] SerializeAtHeight(int height)
      {
        List<BsonDocument> documentsUndo = UndoStored.Query()
          .Where(QueryRange(NAME_FIELD_ID_RECORD))
          .Where(Query.GT(NAME_FIELD_HEIGHT, height))
          .ToEnumerable()
          .OrderByDescending(d => d[NAME_FIELD_HEIGHT].AsInt32)
          .ThenBy(d => d[NAME_FIELD_IS_SWEEP].AsBoolean)
          .ToList();

        return SerializeSegment(Accounts.LoadAtHeight(documentsUndo), AtomicSwaps.LoadAtHeight(documentsUndo));
      }

      internal static byte[] SerializeSegment(IEnumerable<Account> accounts, IEnumerable<AtomicSwap> atomicSwaps)
      {
        List<byte> bytesAccounts = new();
        int countAccounts = 0;

        foreach (Account account in accounts)
        {
          bytesAccounts.AddRange(account.ID);
          bytesAccounts.AddRange(BitConverter.GetBytes(account.HeightAccountCreated));
          bytesAccounts.AddRange(BitConverter.GetBytes(account.Nonce));
          bytesAccounts.AddRange(BitConverter.GetBytes(account.Balance));

          countAccounts += 1;
        }

        List<byte> bytesAtomicSwaps = new();
        int countAtomicSwaps = 0;

        foreach (AtomicSwap atomicSwapSerialized in atomicSwaps)
        {
          bytesAtomicSwaps.AddRange(atomicSwapSerialized.ID);
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.Value));
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.AmountBitcoin));
          bytesAtomicSwaps.AddRange(atomicSwapSerialized.IDAccountBitcoin);
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.HeightRefund));
          bytesAtomicSwaps.AddRange(atomicSwapSerialized.IDAccountRefund);
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.Depth));
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.DeadlinePayment));
          bytesAtomicSwaps.AddRange(atomicSwapSerialized.IDAccountReceive);
          bytesAtomicSwaps.AddRange(BitConverter.GetBytes(atomicSwapSerialized.HeightReservation));

          countAtomicSwaps += 1;
        }

        return [.. VarInt.GetBytes(countAccounts), .. bytesAccounts, .. VarInt.GetBytes(countAtomicSwaps), .. bytesAtomicSwaps];
      }

      internal int Install(byte[] segment)
      {
        (List<Account> accounts, List<AtomicSwap> atomicSwaps) = ParseSegment(segment);
        Accounts.Stored.InsertBulk(accounts);
        AtomicSwaps.Stored.InsertBulk(atomicSwaps);
        return accounts.Count + atomicSwaps.Count;
      }

      internal static bool IsSegmentValid(byte[] segment, int indexSegment)
      {
        List<Account> accounts;
        List<AtomicSwap> atomicSwaps;

        try
        {
          (accounts, atomicSwaps) = ParseSegment(segment);
        }
        catch (Exception)
        {
          return false;
        }

        return AreIDsValid(accounts.Select(a => a.ID).ToList(), indexSegment)
          && AreIDsValid(atomicSwaps.Select(l => l.ID).ToList(), indexSegment);
      }

      static bool AreIDsValid(List<byte[]> iDs, int indexSegment)
      {
        for (int i = 0; i < iDs.Count; i += 1)
          if (GetIndexSegment(iDs[i]) != indexSegment || i > 0 && ComparerID.Compare(iDs[i - 1], iDs[i]) >= 0)
            return false;

        return true;
      }

      static (List<Account> accounts, List<AtomicSwap> atomicSwaps) ParseSegment(byte[] segment)
      {
        int index = 0;

        int countAccounts = VarInt.GetInt(segment, ref index);

        if (index + (long)countAccounts * Account.LENGTH_ACCOUNT > segment.Length)
          throw new ProtocolException($"Length {segment.Length} of DB is too short for its {countAccounts} accounts.");

        List<Account> accounts = new();

        for (int i = 0; i < countAccounts; i += 1)
          accounts.Add(new()
          {
            ID = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            HeightAccountCreated = segment.Read<int>(ref index),
            Nonce = segment.Read<int>(ref index),
            Balance = segment.Read<long>(ref index)
          });

        int countAtomicSwaps = VarInt.GetInt(segment, ref index);

        if (index + (long)countAtomicSwaps * AtomicSwap.LENGTH_ATOMIC_SWAP != segment.Length)
          throw new ProtocolException($"Length {segment.Length} of DB does not match its {countAccounts} accounts and {countAtomicSwaps} atomic swaps.");

        List<AtomicSwap> atomicSwaps = new();

        for (int i = 0; i < countAtomicSwaps; i += 1)
          atomicSwaps.Add(new()
          {
            ID = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            Value = segment.Read<long>(ref index),
            AmountBitcoin = segment.Read<long>(ref index),
            IDAccountBitcoin = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            HeightRefund = segment.Read<int>(ref index),
            IDAccountRefund = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            Depth = segment.Read<int>(ref index),
            DeadlinePayment = segment.Read<int>(ref index),
            IDAccountReceive = segment.ReadBytes(ref index, Crypto.LENGTH_HASH160),
            HeightReservation = segment.Read<int>(ref index)
          });

        return (accounts, atomicSwaps);
      }
    }
  }
}
