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

    internal const string PATH_IDS_CUSTOM_TOKEN = nameof(Entries) + "[*]." + nameof(Entry.IDCustomToken);
    const int LENGTH_ENTRY = Crypto.LENGTH_HASH160 + sizeof(long);

    static readonly Comparer<Entry> ComparerEntry = Comparer<Entry>.Create((a, b) => DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken));

    [BsonField]
    internal Issuance Issuance;

    [BsonField]
    List<Entry> Entries = new();


    internal CustomTokens() { }

    internal static int GetCountEntriesCreated(TXBToken tX)
    {
      return tX.TXOutputs.Count(o => o is TXOutputCustomTokenAcceptance { IsRevocation: false } or TXOutputCustomTokenCreation);
    }

    bool IsIssuing(byte[] iDCustomToken)
    {
      return Issuance != null && Issuance.IDCustomToken.IsAllBytesEqual(iDCustomToken);
    }

    internal int VerifyTX(TXBToken tX, CustomTokensPrecedence customTokensPrecedence)
    {
      if (!customTokensPrecedence.IsTransferYielding(tX) && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount) && !IsIssuing(iDCustomToken))
      {
        int index = FindIndex(iDCustomToken);

        if (index < 0 || Entries[index].Balance < amount)
          throw new ProtocolException($"TX {tX} moves more of custom token {iDCustomToken.EncodeIDCustomToken()} than the account holds.");
      }

      foreach (TXOutputCustomTokenDeletion tXOutput in customTokensPrecedence.EnumerateDeletionsEffective(tX))
        if (!IsIssuing(tXOutput.IDCustomToken))
          throw new ProtocolException($"TX {tX} deletes custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account does not issue.");

      int count = GetCount();

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>())
      {
        bool isAccepted = FindIndex(tXOutput.IDCustomToken) >= 0;

        if (IsIssuing(tXOutput.IDCustomToken) && !tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} accepts custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account itself issues.");

        if (isAccepted && !tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} accepts custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account already accepts.");

        if (!isAccepted && tXOutput.IsRevocation)
          throw new ProtocolException($"TX {tX} revokes the acceptance of custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account does not accept.");

        count += tXOutput.IsRevocation ? -1 : 1;
      }

      if (tX.GetIssuanceCreated() is Issuance issuanceCreated && !customTokensPrecedence.IsCreationYielding(tX))
      {
        if (Issuance != null)
          throw new ProtocolException($"TX {tX} creates the custom token {issuanceCreated.GetName()}, but the account already issues {Issuance.GetName()}.");

        if (FindIndex(issuanceCreated.IDCustomToken) >= 0)
          throw new ProtocolException($"TX {tX} creates the custom token {issuanceCreated.GetName()}, which the account already accepts.");

        count += 1;
      }

      return count;
    }

    internal void ApplyTX(TXBToken tX, CustomTokensPrecedence customTokensPrecedence)
    {
      if (!customTokensPrecedence.IsTransferYielding(tX) && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount) && !IsIssuing(iDCustomToken))
        Entries[FindIndex(iDCustomToken)].Balance -= amount;

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>())
      {
        int index = FindIndex(tXOutput.IDCustomToken);

        if (tXOutput.IsRevocation)
          Entries.RemoveAt(index);
        else
          Entries.Insert(~index, new Entry { IDCustomToken = tXOutput.IDCustomToken });
      }

      if (tX.GetIssuanceCreated() is Issuance issuanceCreated && !customTokensPrecedence.IsCreationYielding(tX))
        Issuance = issuanceCreated;
    }

    internal void VerifyReceive(TXOutputCustomToken tXOutput)
    {
      if (!IsIssuing(tXOutput.IDCustomToken) && FindIndex(tXOutput.IDCustomToken) < 0)
        throw new ProtocolException($"Account {tXOutput.IDAccount.BinaryToBase58Check()} does not accept custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}.");
    }

    internal bool TryReceive(byte[] iDCustomToken, long amount)
    {
      int index = FindIndex(iDCustomToken);

      if (index < 0)
        return false;

      Entries[index].Balance += Math.Min(amount, long.MaxValue - Entries[index].Balance);

      return true;
    }

    internal long TryDelete(byte[] iDCustomToken)
    {
      int index = FindIndex(iDCustomToken);

      if (index < 0)
        return 0;

      long amount = Entries[index].Balance;
      Entries[index].Balance = 0;

      return amount;
    }

    internal long GetBalance(byte[] iDCustomToken)
    {
      return Entries[FindIndex(iDCustomToken)].Balance;
    }

    int FindIndex(byte[] iDCustomToken)
    {
      return Entries.BinarySearch(new Entry { IDCustomToken = iDCustomToken }, ComparerEntry);
    }

    internal int GetCount()
    {
      return Entries.Count + (Issuance == null ? 0 : 1);
    }

    internal int GetLength()
    {
      return Entries.Count * LENGTH_ENTRY + (Issuance == null ? 0 : Issuance.LENGTH_ISSUANCE);
    }

    internal byte[] Serialize()
    {
      List<byte> bytes = [.. BitConverter.GetBytes(Issuance != null)];

      if (Issuance != null)
        bytes.AddRange(Issuance.GetBytes());

      bytes.AddRange(VarInt.GetBytes(Entries.Count));

      foreach (Entry entry in Entries)
      {
        bytes.AddRange(entry.IDCustomToken);
        bytes.AddRange(BitConverter.GetBytes(entry.Balance));
      }

      return bytes.ToArray();
    }

    internal static CustomTokens Parse(byte[] iDAccount, byte[] buffer, ref int index)
    {
      CustomTokens customTokens = new();

      byte byteIssuance = buffer.Read<byte>(ref index);

      if (byteIssuance > 1)
        throw new ProtocolException($"Byte {byteIssuance} before the custom tokens of account {iDAccount.BinaryToBase58Check()} is neither 0 nor 1.");

      if (byteIssuance == 1)
        customTokens.Issuance = Issuance.Parse(iDAccount, buffer, ref index);

      int count = VarInt.GetInt(buffer, ref index);

      for (int i = 0; i < count; i += 1)
      {
        Entry entry = new()
        {
          IDCustomToken = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160),
          Balance = buffer.Read<long>(ref index)
        };

        if (i > 0 && ComparerEntry.Compare(customTokens.Entries[i - 1], entry) >= 0)
          throw new ProtocolException($"Custom token {entry.IDCustomToken.EncodeIDCustomToken()} is not sorted strictly ascending.");

        customTokens.Entries.Add(entry);
      }

      return customTokens;
    }
  }
}
