using LiteDB;
using System.Text;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class CustomTokens
  {
    class Entry
    {
      [BsonField]
      internal byte[] IDCustomToken;

      [BsonField]
      internal long Balance;


      internal Entry() { }
    }

    const int LENGTH_ENTRY = Crypto.LENGTH_HASH160 + sizeof(long);

    const int LENGTH_PREFIX_NAME = 4;
    const int LENGTH_MAX_NAME = Crypto.LENGTH_HASH160 - LENGTH_PREFIX_NAME;

    static readonly Comparer<Entry> ComparerEntry = Comparer<Entry>.Create((a, b) => DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken));

    [BsonField]
    List<Entry> Entries = new();


    internal CustomTokens() { }

    internal static int GetCountAcceptances(TXBToken tX)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>().Count(o => !o.IsRevocation);
    }

    internal static byte[] CreateIDName(string name)
    {
      byte[] iDName = [.. new byte[LENGTH_PREFIX_NAME], .. Encoding.ASCII.GetBytes(name)];
      Array.Resize(ref iDName, Crypto.LENGTH_HASH160);

      if (ParseName(iDName) != name)
        throw new ProtocolException($"The name {name} must have 1 to {LENGTH_MAX_NAME} characters, each a capital letter from A to Z or a digit.", "name");

      return iDName;
    }

    internal static string ParseName(byte[] iDCustomToken)
    {
      if (iDCustomToken.AsSpan(0, LENGTH_PREFIX_NAME).ContainsAnyExcept((byte)0))
        return null;

      ReadOnlySpan<byte> bytesName = iDCustomToken.AsSpan(LENGTH_PREFIX_NAME).TrimEnd((byte)0);

      foreach (byte character in bytesName)
        if (character is not (>= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9'))
          return null;

      return bytesName.Length == 0 ? null : Encoding.ASCII.GetString(bytesName);
    }

    internal static string GetNameRegistered(TXBToken tX)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>()
        .Where(o => !o.IsRevocation)
        .Select(o => ParseName(o.IDCustomToken))
        .FirstOrDefault(n => n != null);
    }

    internal string GetName()
    {
      return Entries.Select(e => ParseName(e.IDCustomToken)).FirstOrDefault(n => n != null);
    }

    static bool IsMinting(byte[] iDCustomToken, TXBToken tX)
    {
      return iDCustomToken.IsAllBytesEqual(tX.IDAccountSource);
    }

    internal int VerifyTX(TXBToken tX, bool isTransferYielding, bool isNameYielding)
    {
      if (!isTransferYielding && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount) && !IsMinting(iDCustomToken, tX))
      {
        int index = FindIndex(iDCustomToken);

        if (index < 0 || Entries[index].Balance < amount)
          throw new ProtocolException($"TX {tX} moves more of custom token {iDCustomToken.BinaryToBase58Check()} than the account holds.");
      }

      int count = Entries.Count;
      int countNames = GetName() == null ? 0 : 1;

      foreach (TXOutputCustomTokenAcceptance tXOutput in EnumerateAcceptancesEffective(tX, isNameYielding))
      {
        bool isAccepted = FindIndex(tXOutput.IDCustomToken) >= 0;

        if (isAccepted && !tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} accepts custom token {tXOutput.IDCustomToken.BinaryToBase58Check()}, which the account already accepts.");

        if (!isAccepted && tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} revokes the acceptance of custom token {tXOutput.IDCustomToken.BinaryToBase58Check()}, which the account does not accept.");

        int countChange = tXOutput.IsRevocation ? -1 : 1;

        count += countChange;

        if (ParseName(tXOutput.IDCustomToken) != null)
          countNames += countChange;
      }

      if (countNames > 1)
        throw new ProtocolException($"TX {tX} registers the name {GetNameRegistered(tX)}, but the account already holds the name {GetName()}.");

      return count;
    }

    internal void ApplyTX(TXBToken tX, bool isTransferYielding, bool isNameYielding)
    {
      if (!isTransferYielding && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount) && !IsMinting(iDCustomToken, tX))
        Entries[FindIndex(iDCustomToken)].Balance -= amount;

      foreach (TXOutputCustomTokenAcceptance tXOutput in EnumerateAcceptancesEffective(tX, isNameYielding))
      {
        int index = FindIndex(tXOutput.IDCustomToken);

        if (tXOutput.IsRevocation)
          Entries.RemoveAt(index);
        else
          Entries.Insert(~index, new Entry { IDCustomToken = tXOutput.IDCustomToken });
      }
    }

    IEnumerable<TXOutputCustomTokenAcceptance> EnumerateAcceptancesEffective(TXBToken tX, bool isNameYielding)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>()
        .Where(o => ParseName(o.IDCustomToken) == null || (o.IsRevocation ? FindIndex(o.IDCustomToken) >= 0 : !isNameYielding));
    }

    internal void VerifyReceive(TXOutputCustomToken tXOutput)
    {
      if (FindIndex(tXOutput.IDCustomToken) < 0)
        throw new ProtocolException($"Account {tXOutput.IDAccount.BinaryToBase58Check()} does not accept custom token {tXOutput.IDCustomToken.BinaryToBase58Check()}.");
    }

    internal bool TryReceive(byte[] iDCustomToken, long amount)
    {
      int index = FindIndex(iDCustomToken);

      if (index < 0)
        return false;

      Entries[index].Balance += Math.Min(amount, long.MaxValue - Entries[index].Balance);

      return true;
    }

    internal bool TryDelete(byte[] iDCustomToken)
    {
      int index = FindIndex(iDCustomToken);

      if (index < 0 || Entries[index].Balance == 0)
        return false;

      Entries[index].Balance = 0;

      return true;
    }

    int FindIndex(byte[] iDCustomToken)
    {
      return Entries.BinarySearch(new Entry { IDCustomToken = iDCustomToken }, ComparerEntry);
    }

    internal int GetCount()
    {
      return Entries.Count;
    }

    internal int GetLength()
    {
      return Entries.Count * LENGTH_ENTRY;
    }

    internal byte[] Serialize()
    {
      List<byte> bytes = [.. VarInt.GetBytes(Entries.Count)];

      foreach (Entry entry in Entries)
      {
        bytes.AddRange(entry.IDCustomToken);
        bytes.AddRange(BitConverter.GetBytes(entry.Balance));
      }

      return bytes.ToArray();
    }

    internal static CustomTokens Parse(byte[] buffer, ref int index)
    {
      int count = VarInt.GetInt(buffer, ref index);

      CustomTokens customTokens = new();

      for (int i = 0; i < count; i += 1)
      {
        Entry entry = new()
        {
          IDCustomToken = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160),
          Balance = buffer.Read<long>(ref index)
        };

        if (i > 0 && ComparerEntry.Compare(customTokens.Entries[i - 1], entry) >= 0)
          throw new ProtocolException($"Custom token {entry.IDCustomToken.BinaryToBase58Check()} is not sorted strictly ascending.");

        customTokens.Entries.Add(entry);
      }

      return customTokens;
    }
  }
}
