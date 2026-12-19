using LiteDB;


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

    static readonly Comparer<Entry> ComparerEntry = Comparer<Entry>.Create((a, b) => DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken));

    [BsonField]
    List<Entry> Entries = new();


    internal CustomTokens() { }

    internal static int GetCountAcceptances(TXBToken tX)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>().Count(o => !o.IsRevocation);
    }

    internal int VerifyTX(TXBToken tX)
    {
      int count = Entries.Count;

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>())
      {
        bool isAccepted = FindIndex(tXOutput.IDCustomToken) >= 0;

        if (isAccepted && !tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} accepts custom token {tXOutput.IDCustomToken.BinaryToBase58Check()}, which the account already accepts.");

        if (!isAccepted && tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} revokes the acceptance of custom token {tXOutput.IDCustomToken.BinaryToBase58Check()}, which the account does not accept.");

        count += tXOutput.IsRevocation ? -1 : 1;
      }

      return count;
    }

    internal void ApplyTX(TXBToken tX)
    {
      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>())
      {
        int index = FindIndex(tXOutput.IDCustomToken);

        if (tXOutput.IsRevocation)
          Entries.RemoveAt(index);
        else
          Entries.Insert(~index, new Entry { IDCustomToken = tXOutput.IDCustomToken });
      }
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
