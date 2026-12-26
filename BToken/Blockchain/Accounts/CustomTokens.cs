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

    class Offer
    {
      [BsonField]
      internal byte[] IDCustomToken;

      [BsonField]
      internal byte[] IDAccount;

      [BsonField]
      internal long Amount;


      internal Offer() { }
    }

    internal const string PATH_IDS_CUSTOM_TOKEN = nameof(Entries) + "[*]." + nameof(Entry.IDCustomToken);
    internal const string PATH_IDS_CUSTOM_TOKEN_OFFERED = nameof(Offers) + "[*]." + nameof(Offer.IDCustomToken);
    internal const string PATH_IDS_CUSTOM_TOKEN_ISSUED = nameof(Issuances) + "[*]." + nameof(Issuance.IDCustomToken);
    internal const string PATH_NAMES_ISSUED = nameof(Issuances) + "[*]." + nameof(Issuance.BytesName);
    internal const string PATH_IDS_ACCOUNT_OFFERED = nameof(Offers) + "[*]." + nameof(Offer.IDAccount);
    const int COUNT_ENTRIES_CREATION = 2;
    const int LENGTH_ENTRY = Crypto.LENGTH_HASH160 + sizeof(long);
    const int LENGTH_OFFER = 2 * Crypto.LENGTH_HASH160 + sizeof(long);

    static readonly Comparer<Issuance> ComparerIssuance = Comparer<Issuance>.Create((a, b) => DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken));

    static readonly Comparer<Entry> ComparerEntry = Comparer<Entry>.Create((a, b) => DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken));

    static readonly Comparer<Offer> ComparerOffer = Comparer<Offer>.Create((a, b) =>
    {
      int comparisonIDCustomToken = DatabaseAccounts.ComparerID.Compare(a.IDCustomToken, b.IDCustomToken);

      return comparisonIDCustomToken != 0 ? comparisonIDCustomToken : DatabaseAccounts.ComparerID.Compare(a.IDAccount, b.IDAccount);
    });

    [BsonField]
    internal List<Issuance> Issuances = new();

    [BsonField]
    List<Entry> Entries = new();

    [BsonField]
    List<Offer> Offers = new();


    internal CustomTokens() { }

    internal static IEnumerable<byte[]> EnumerateIDsAccountEntryCreated(TXBToken tX)
    {
      foreach (TXOutput tXOutput in tX.TXOutputs)
        if (tXOutput is TXOutputCustomTokenAcceptance { IsRevocation: false } or TXOutputCustomTokenOffer { Amount: > 0 })
          yield return tX.IDAccountSource;
        else if (tXOutput is TXOutputCustomToken { KeyPublicReceive: not null } tXOutputCustomToken)
          yield return tXOutputCustomToken.IDAccount;
        else if (tXOutput is TXOutputCustomTokenCreation)
          for (int i = 0; i < COUNT_ENTRIES_CREATION; i += 1)
            yield return tX.IDAccountSource;
    }

    internal bool IsIssuing(byte[] iDCustomToken)
    {
      return FindIndexIssuance(iDCustomToken) >= 0;
    }

    internal void VerifyTX(TXBToken tX, CustomTokensPrecedence customTokensPrecedence)
    {
      if (!customTokensPrecedence.IsTransferYielding(tX) && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount))
      {
        int index = FindIndex(iDCustomToken);

        if (index < 0 || Entries[index].Balance < amount)
          throw new ProtocolException($"TX {tX} moves more of custom token {iDCustomToken.EncodeIDCustomToken()} than the account holds.");

        if (tX.GetOutputCustomToken() == null && Issuance.IsIDTransferOnlyToIssuer(iDCustomToken) && !IsIssuing(iDCustomToken))
          throw new ProtocolException($"TX {tX} offers or swaps custom token {iDCustomToken.EncodeIDCustomToken()}, which only its issuer may offer or swap.");
      }

      foreach (TXOutputCustomTokenDeletion tXOutput in customTokensPrecedence.EnumerateDeletionsEffective(tX))
        if (!IsIssuing(tXOutput.IDCustomToken))
          throw new ProtocolException($"TX {tX} deletes custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account does not issue.");

      foreach (TXOutputCustomTokenMint tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenMint>())
        if (!IsIssuing(tXOutput.IDCustomToken) && !customTokensPrecedence.IsIssuanceYielding(tX, tXOutput.IDCustomToken))
          throw new ProtocolException($"TX {tX} mints custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account does not issue.");

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>().Where(o => o.IsRevocation))
      {
        if (IsIssuing(tXOutput.IDCustomToken))
          throw new ProtocolException($"TX {tX} revokes the acceptance of custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account itself issues.");

        if (FindIndex(tXOutput.IDCustomToken) < 0)
          throw new ProtocolException($"TX {tX} revokes the acceptance of custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}, which the account does not accept.");
      }

      if (tX.GetOutputCustomTokenOffer() is TXOutputCustomTokenOffer tXOutputOffer)
      {
        int indexOffer = FindIndexOffer(tXOutputOffer.IDCustomToken, tXOutputOffer.IDAccount);
        bool isYielding = customTokensPrecedence.IsCustomTokenYielding(tX, tXOutputOffer.IDCustomToken);

        if (tXOutputOffer.Amount == 0 && indexOffer < 0 && !isYielding)
          throw new ProtocolException($"TX {tX} retracts an offer of custom token {tXOutputOffer.IDCustomToken.EncodeIDCustomToken()} to {tXOutputOffer.IDAccount.BinaryToBase58Check()}, which the account does not make.");

        if (indexOffer >= 0 && !isYielding && Offers[indexOffer].Amount > long.MaxValue - tXOutputOffer.Amount)
          throw new ProtocolException($"TX {tX} raises the offer of custom token {tXOutputOffer.IDCustomToken.EncodeIDCustomToken()} to {tXOutputOffer.IDAccount.BinaryToBase58Check()} above the highest amount.");
      }

      if (tX.GetIssuanceCreated() is Issuance issuanceCreated
        && !customTokensPrecedence.IsCreationYielding(tX)
        && Issuances.Any(i => i.BytesName.IsAllBytesEqual(issuanceCreated.BytesName)))
        throw new ProtocolException($"TX {tX} creates the custom token {issuanceCreated.GetName()}, but the account already issues a custom token with this name.");
    }

    internal void ApplyTX(TXBToken tX, CustomTokensPrecedence customTokensPrecedence)
    {
      if (!customTokensPrecedence.IsTransferYielding(tX) && tX.GetCustomTokenMoved() is (byte[] iDCustomToken, long amount))
        Entries[FindIndex(iDCustomToken)].Balance -= amount;

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>())
      {
        if (tXOutput.IsRevocation)
          Entries.RemoveAt(FindIndex(tXOutput.IDCustomToken));
        else
          TryReceive(tXOutput.IDCustomToken, customTokensPrecedence.IsAcceptanceYielding(tX, tXOutput) ? 0 : tXOutput.Amount, isAccepted: true);
      }

      if (tX.GetOutputCustomTokenOffer() is TXOutputCustomTokenOffer tXOutputOffer)
      {
        int indexOffer = FindIndexOffer(tXOutputOffer.IDCustomToken, tXOutputOffer.IDAccount);

        if (tXOutputOffer.Amount == 0)
        {
          long amountRetracted = 0;

          if (indexOffer >= 0)
          {
            amountRetracted = Offers[indexOffer].Amount;
            Offers.RemoveAt(indexOffer);
          }

          if (!customTokensPrecedence.IsIssuanceYielding(tX, tXOutputOffer.IDCustomToken))
            TryReceive(tXOutputOffer.IDCustomToken, amountRetracted, isAccepted: true);
        }
        else if (!customTokensPrecedence.IsCustomTokenYielding(tX, tXOutputOffer.IDCustomToken))
        {
          if (indexOffer < 0)
          {
            indexOffer = ~indexOffer;
            Offers.Insert(indexOffer, new Offer { IDCustomToken = tXOutputOffer.IDCustomToken, IDAccount = tXOutputOffer.IDAccount });
          }

          Offers[indexOffer].Amount += tXOutputOffer.Amount;
        }
      }

      foreach (TXOutputCustomTokenMint tXOutput in tX.TXOutputs.OfType<TXOutputCustomTokenMint>())
        if (!customTokensPrecedence.IsIssuanceYielding(tX, tXOutput.IDCustomToken))
          TryReceive(tXOutput.IDCustomToken, tXOutput.Amount, isAccepted: false);

      if (tX.GetIssuanceCreated() is Issuance issuanceCreated && !customTokensPrecedence.IsCreationYielding(tX))
      {
        Issuances.Insert(~FindIndexIssuance(issuanceCreated.IDCustomToken), issuanceCreated);
        TryReceive(issuanceCreated.IDCustomToken, 0, isAccepted: true);
      }
    }

    internal void VerifyReceive(TXOutputCustomToken tXOutput)
    {
      if (tXOutput.KeyPublicReceive == null && FindIndex(tXOutput.IDCustomToken) < 0)
        throw new ProtocolException($"Account {tXOutput.IDAccount.BinaryToBase58Check()} does not accept custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()}.");
    }

    internal void VerifyTransfer(TXOutputCustomToken tXOutput, CustomTokens customTokensSource)
    {
      if (Issuance.IsIDTransferOnlyToIssuer(tXOutput.IDCustomToken) && !IsIssuing(tXOutput.IDCustomToken) && !customTokensSource.IsIssuing(tXOutput.IDCustomToken))
        throw new ProtocolException($"Custom token {tXOutput.IDCustomToken.EncodeIDCustomToken()} is sent to {tXOutput.IDAccount.BinaryToBase58Check()}, but may only be transferred from or to its issuer.");
    }

    internal bool TryReceive(byte[] iDCustomToken, long amount, bool isAccepted)
    {
      int index = FindIndex(iDCustomToken);

      if (index < 0)
      {
        if (!isAccepted)
          return false;

        index = ~index;
        Entries.Insert(index, new Entry { IDCustomToken = iDCustomToken });
      }

      Entries[index].Balance += Math.Min(amount, long.MaxValue - Entries[index].Balance);

      return true;
    }

    internal void VerifyOffer(byte[] iDCustomToken, byte[] iDAccountReceiving, decimal amount)
    {
      int index = FindIndexOffer(iDCustomToken, iDAccountReceiving);

      if (index < 0 || Offers[index].Amount < amount)
        throw new ProtocolException($"The offer of custom token {iDCustomToken.EncodeIDCustomToken()} to {iDAccountReceiving.BinaryToBase58Check()} does not cover the accepted amount {amount}.");
    }

    internal void SpendOffer(byte[] iDCustomToken, byte[] iDAccountReceiving, long amount)
    {
      VerifyOffer(iDCustomToken, iDAccountReceiving, amount);

      int index = FindIndexOffer(iDCustomToken, iDAccountReceiving);

      Offers[index].Amount -= amount;

      if (Offers[index].Amount == 0)
        Offers.RemoveAt(index);
    }

    internal long TryDelete(byte[] iDCustomToken)
    {
      long amount = GetAmountHeldAndOffered(iDCustomToken);
      int index = FindIndex(iDCustomToken);

      if (index >= 0)
        Entries[index].Balance = 0;

      Offers.RemoveAll(o => o.IDCustomToken.IsAllBytesEqual(iDCustomToken));

      return amount;
    }

    internal long GetAmountHeldAndOffered(byte[] iDCustomToken)
    {
      int index = FindIndex(iDCustomToken);
      long amount = index < 0 ? 0 : Entries[index].Balance;

      foreach (Offer offer in Offers.Where(o => o.IDCustomToken.IsAllBytesEqual(iDCustomToken)))
        amount += Math.Min(offer.Amount, long.MaxValue - amount);

      return amount;
    }

    internal long GetBalance(byte[] iDCustomToken)
    {
      return Entries[FindIndex(iDCustomToken)].Balance;
    }

    internal decimal GetAmountOffered(byte[] iDCustomToken)
    {
      return Offers.Where(o => o.IDCustomToken.IsAllBytesEqual(iDCustomToken)).Sum(o => (decimal)o.Amount);
    }

    internal IEnumerable<(byte[] iDCustomToken, long amount)> EnumerateOffers(byte[] iDAccountReceiving)
    {
      return Offers.Where(o => o.IDAccount.IsAllBytesEqual(iDAccountReceiving)).Select(o => (o.IDCustomToken, o.Amount));
    }

    int FindIndexIssuance(byte[] iDCustomToken)
    {
      return Issuances.BinarySearch(new Issuance { IDCustomToken = iDCustomToken }, ComparerIssuance);
    }

    int FindIndex(byte[] iDCustomToken)
    {
      return Entries.BinarySearch(new Entry { IDCustomToken = iDCustomToken }, ComparerEntry);
    }

    int FindIndexOffer(byte[] iDCustomToken, byte[] iDAccount)
    {
      return Offers.BinarySearch(new Offer { IDCustomToken = iDCustomToken, IDAccount = iDAccount }, ComparerOffer);
    }

    internal int GetCount()
    {
      return Entries.Count + Offers.Count + Issuances.Count;
    }

    internal int GetLength()
    {
      return Entries.Count * LENGTH_ENTRY + Offers.Count * LENGTH_OFFER + Issuances.Sum(i => i.GetLength());
    }

    internal byte[] Serialize()
    {
      List<byte> bytes = [.. VarInt.GetBytes(Issuances.Count)];

      foreach (Issuance issuance in Issuances)
        bytes.AddRange(issuance.GetBytes());

      bytes.AddRange(VarInt.GetBytes(Entries.Count));

      foreach (Entry entry in Entries)
      {
        bytes.AddRange(entry.IDCustomToken);
        bytes.AddRange(BitConverter.GetBytes(entry.Balance));
      }

      bytes.AddRange(VarInt.GetBytes(Offers.Count));

      foreach (Offer offer in Offers)
      {
        bytes.AddRange(offer.IDCustomToken);
        bytes.AddRange(offer.IDAccount);
        bytes.AddRange(BitConverter.GetBytes(offer.Amount));
      }

      return bytes.ToArray();
    }

    internal static CustomTokens Parse(byte[] iDAccount, byte[] buffer, ref int index)
    {
      CustomTokens customTokens = new();

      int countIssuances = VarInt.GetInt(buffer, ref index);
      HashSet<string> names = new();

      for (int i = 0; i < countIssuances; i += 1)
      {
        Issuance issuance = Issuance.Parse(iDAccount, buffer, ref index);

        if (i > 0 && ComparerIssuance.Compare(customTokens.Issuances[i - 1], issuance) >= 0)
          throw new ProtocolException($"Issuance of custom token {issuance.IDCustomToken.EncodeIDCustomToken()} is not sorted strictly ascending.");

        if (!names.Add(issuance.GetName()))
          throw new ProtocolException($"Account {iDAccount.BinaryToBase58Check()} issues two custom tokens with the name {issuance.GetName()}.");

        customTokens.Issuances.Add(issuance);
      }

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

      int countOffers = VarInt.GetInt(buffer, ref index);

      for (int i = 0; i < countOffers; i += 1)
      {
        Offer offer = new()
        {
          IDCustomToken = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160),
          IDAccount = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160),
          Amount = buffer.Read<long>(ref index)
        };

        if (offer.Amount <= 0)
          throw new ProtocolException($"Amount {offer.Amount} of an offer of custom token {offer.IDCustomToken.EncodeIDCustomToken()} is not above zero.");

        if (i > 0 && ComparerOffer.Compare(customTokens.Offers[i - 1], offer) >= 0)
          throw new ProtocolException($"Offer of custom token {offer.IDCustomToken.EncodeIDCustomToken()} to {offer.IDAccount.BinaryToBase58Check()} is not sorted strictly ascending.");

        customTokens.Offers.Add(offer);
      }

      return customTokens;
    }
  }
}
