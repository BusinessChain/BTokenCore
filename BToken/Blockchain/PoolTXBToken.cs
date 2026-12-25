namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected class PoolTXBToken
  {
    class TXBundle
    {
      internal byte[] IDAccountSource;
      internal int SequenceNumberTX;
      internal double FeePerByte;
      internal long Fee;
      internal long CountBytes;
      internal List<TXBToken> TXs = new();

      internal TXBundle(TXBToken tX, int sequenceNumberTX)
      {
        IDAccountSource = tX.IDAccountSource;
        SequenceNumberTX = sequenceNumberTX;
        FeePerByte = tX.GetFeePerByte();
        Fee = tX.Fee;
        CountBytes = tX.CountBytes;
        TXs = new List<TXBToken> { tX };
      }
    }

    const int COUNT_TXS_MAX_ACCOUNT = 25;

    const double FEE_PER_BYTE_INCREMENT = 1;

    DatabaseAccounts Accounts;

    long CountBytesMaxPool;

    int SequenceNumberTX;

    int SequenceNumberTXLowest;

    long CountBytesTXs;

    internal Dictionary<byte[], (TXBToken tX, int sequenceNumberTX, string iPPeerRelaying)> TXsByHash = new(new EqualityComparerByteArray());

    Dictionary<byte[], (List<TXBundle> tXBundles, Account account)> TXsByIDAccountSource = new(new EqualityComparerByteArray());

    SortedSet<TXBundle> TXBundlesSortedByFee = new(Comparer<TXBundle>.Create((a, b) =>
    {
      int comparisonFeePerByte = b.FeePerByte.CompareTo(a.FeePerByte);

      if (comparisonFeePerByte != 0)
        return comparisonFeePerByte;

      return a.SequenceNumberTX.CompareTo(b.SequenceNumberTX);
    }));

    Dictionary<byte[], long> ValuePendingByIDPaid = new(new EqualityComparerByteArray());

    HashSet<byte[]> IDsCreatedPending = new(new EqualityComparerByteArray());

    int[] CountsCreatedPending = new int[COUNT_SEGMENTS];

    int[] CountsEntriesNext;

    long CountEntriesMaxNext;

    static readonly CustomTokensPrecedence CustomTokensPrecedenceNone = new([]);


    internal PoolTXBToken(DatabaseAccounts accounts, long countBytesMaxPool)
    {
      Accounts = accounts;
      CountBytesMaxPool = countBytesMaxPool;
    }

    internal void AddTX(TX tX, string iPPeerRelaying)
    {
      TXBToken tXBToken = tX as TXBToken;

      if (!tXBToken.IsHeightValid(Accounts.GetHeightBlockAppliedLast() + 1))
        throw new ProtocolException($"TX {tXBToken.Hash.ToHexString()} with LockTime {tXBToken.LockTime} is invalid for the next block.");

      if (CountBytesTXs + tXBToken.CountBytes > CountBytesMaxPool &&
        tXBToken.GetFeePerByte() < TXBundlesSortedByFee.Max.FeePerByte + FEE_PER_BYTE_INCREMENT)
        throw new ProtocolException($"TX {tXBToken.Hash.ToHexString()} does not outbid the full pool by the fee increment.");

      if (!TXsByIDAccountSource.TryGetValue(tXBToken.IDAccountSource, out (List<TXBundle> tXBundles, Account account) accountInPool))
        accountInPool = (
          new List<TXBundle>(),
          Accounts.LoadAccountNext(tXBToken.IDAccountSource)
            ?? throw new ProtocolException($"Account {tXBToken.IDAccountSource.ToHexString()} of TX {tXBToken.Hash.ToHexString()} does not exist after the next sweep."));

      if (accountInPool.tXBundles.Sum(b => b.TXs.Count) >= COUNT_TXS_MAX_ACCOUNT)
        throw new ProtocolException($"TX {tXBToken.Hash.ToHexString()} exceeds the {COUNT_TXS_MAX_ACCOUNT} pool TXs allowed per account.");

      List<byte[]> iDsCreated = GetIDsCreated(tXBToken);

      int indexSegmentSource = DatabaseAccounts.GetIndexSegment(tXBToken.IDAccountSource);
      int countEntriesCreated = CustomTokens.GetCountEntriesCreated(tXBToken);

      foreach (IGrouping<int, byte[]> iDsCreatedSegment in iDsCreated.GroupBy(DatabaseAccounts.GetIndexSegment))
        if (!IsSegmentOpen(iDsCreatedSegment.Key, iDsCreatedSegment.Count() + (iDsCreatedSegment.Key == indexSegmentSource ? countEntriesCreated : 0)))
          throw new ProtocolException(
            $"TX {tXBToken.Hash.ToHexString()} pays to {string.Join(", ", iDsCreatedSegment.Select(id => id.BinaryToBase58Check()))}, " +
            $"whose segment {iDsCreatedSegment.Key} accepts no new accounts at the moment. Ask the receiver for a different address.");

      if (countEntriesCreated > 0 && !IsSegmentOpen(indexSegmentSource, countEntriesCreated))
        throw new ProtocolException(
          $"TX {tXBToken.Hash.ToHexString()} accepts, offers or creates custom tokens for {tXBToken.IDAccountSource.BinaryToBase58Check()}, " +
          $"whose segment {indexSegmentSource} has no room for them at the moment.");

      VerifyAccountsOther(tXBToken, accountInPool.account);

      accountInPool.account.SpendTX(tXBToken, CustomTokensPrecedenceNone);

      TXsByIDAccountSource[tXBToken.IDAccountSource] = accountInPool;

      InsertTX(tXBToken, iPPeerRelaying, isFromBlockRolledBack: false);

      foreach (byte[] iDCreated in iDsCreated)
        SetCreationPending(iDCreated, isCreationPending: true);

      InsertTXInTXBundlesSortedByFee(tXBToken);

      EvictTXsOverCap();

      if (!TXsByHash.ContainsKey(tXBToken.Hash))
        throw new ProtocolException($"TX {tXBToken.Hash.ToHexString()} ranks too low for the full pool.");
    }

    void VerifyAccountsOther(TXBToken tX, Account accountSource)
    {
      if (tX.GetIssuanceCreated() is Issuance issuance
        && Accounts.LoadAccountNextByName(issuance.BytesName) is Account accountHolding)
        throw new ProtocolException($"TX {tX.Hash.ToHexString()} registers the name {issuance.GetName()}, which account {accountHolding.ID.BinaryToBase58Check()} holds.");

      if (tX.GetOutputCustomToken() is TXOutputCustomToken tXOutputCustomToken)
      {
        Account account = Accounts.LoadAccountNext(tXOutputCustomToken.IDAccount)
          ?? throw new ProtocolException($"Account {tXOutputCustomToken.IDAccount.BinaryToBase58Check()} receiving custom tokens does not exist after the next sweep.");

        account.CustomTokens.VerifyReceive(tXOutputCustomToken);
        account.CustomTokens.VerifyTransfer(tXOutputCustomToken, accountSource.CustomTokens);
      }

      foreach (TXOutputCustomTokenAcceptance tXOutput in tX.EnumerateAcceptancesOffer())
      {
        Account accountOffering = Accounts.LoadAccountNext(tXOutput.IDAccountOffering)
          ?? throw new ProtocolException($"Account {tXOutput.IDAccountOffering.BinaryToBase58Check()} offering custom tokens does not exist after the next sweep.");

        accountOffering.CustomTokens.VerifyOffer(tXOutput.IDCustomToken, tX.IDAccountSource, tXOutput.Amount + SumAcceptedEarlier(tX, tXOutput));
      }
    }

    decimal SumAcceptedEarlier(TXBToken tX, TXOutputCustomTokenAcceptance tXOutput)
    {
      if (!TXsByIDAccountSource.TryGetValue(tX.IDAccountSource, out (List<TXBundle> tXBundles, Account account) accountInPool))
        return 0;

      return accountInPool.tXBundles
        .SelectMany(b => b.TXs)
        .TakeWhile(t => t != tX)
        .Where(t => TXsByHash.ContainsKey(t.Hash))
        .SelectMany(t => t.EnumerateAcceptancesOffer())
        .Where(o => o.IDAccountOffering.IsAllBytesEqual(tXOutput.IDAccountOffering) && o.IDCustomToken.IsAllBytesEqual(tXOutput.IDCustomToken))
        .Sum(o => (decimal)o.Amount);
    }

    internal Account LoadAccountPending(byte[] iDAccount)
    {
      if (TXsByIDAccountSource.TryGetValue(iDAccount, out (List<TXBundle> tXBundles, Account account) accountInPool))
        return accountInPool.account;

      return Accounts.LoadAccountNext(iDAccount);
    }

    internal long GetValueIncomingPending(byte[] iDAccount)
    {
      return ValuePendingByIDPaid.GetValueOrDefault(iDAccount);
    }

    internal void ReturnTXs(Block block)
    {
      for (int i = block.TXs.Count - 1; i > 0; i--)
        InsertTX((TXBToken)block.TXs[i], iPPeerRelaying: null, isFromBlockRolledBack: true);

      RemoveTXsHeightInvalid(block.Header.Height);

      CountsEntriesNext = null;

      ReverifyAccounts(TXsByIDAccountSource.Keys.ToList());

      RetestCreations(ValuePendingByIDPaid.Keys.ToList());

      EvictTXsOverCap();
    }

    internal void Clear()
    {
      TXsByHash.Clear();
      TXsByIDAccountSource.Clear();
      TXBundlesSortedByFee.Clear();
      ValuePendingByIDPaid.Clear();
      IDsCreatedPending.Clear();
      CountsCreatedPending = new int[COUNT_SEGMENTS];
      CountsEntriesNext = null;
      CountBytesTXs = 0;
      SequenceNumberTX = 0;
      SequenceNumberTXLowest = 0;
    }

    static IEnumerable<(byte[] iD, long value)> GetOutputsPaid(TXBToken tX)
    {
      foreach (TXOutput tXOutput in tX.TXOutputs)
        if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0)
          yield return (tXOutputP2PKH.IDAccount, tXOutputP2PKH.Value);
    }

    static IEnumerable<byte[]> GetIDsPaid(TXBToken tX)
    {
      return GetOutputsPaid(tX)
        .Select(o => o.iD)
        .Distinct(new EqualityComparerByteArray());
    }

    List<byte[]> GetIDsCreated(TXBToken tX)
    {
      return GetIDsPaid(tX)
        .Where(id => !IsAccountExistingNext(id))
        .ToList();
    }

    internal bool CanReceive(byte[] iDAccount)
    {
      return IsAccountExistingNext(iDAccount) || IsSegmentOpen(DatabaseAccounts.GetIndexSegment(iDAccount), 1);
    }

    internal bool IsAccountExistingNext(byte[] iDAccount)
    {
      return ValuePendingByIDPaid.ContainsKey(iDAccount) || Accounts.LoadAccountNext(iDAccount) != null;
    }

    internal bool IsAnySegmentOpen()
    {
      return Enumerable.Range(0, COUNT_SEGMENTS).Any(indexSegment => IsSegmentOpen(indexSegment, 1));
    }

    bool IsSegmentOpen(int indexSegment, int countEntriesCreated)
    {
      LoadCountsNextIfMissing();

      return CountsEntriesNext[indexSegment] + CountsCreatedPending[indexSegment] + countEntriesCreated <= CountEntriesMaxNext;
    }

    void LoadCountsNextIfMissing()
    {
      if (CountsEntriesNext == null)
        (CountsEntriesNext, CountEntriesMaxNext) = Accounts.LoadCountsEntriesPerSegmentNext();
    }

    void SetCreationPending(byte[] iDAccount, bool isCreationPending)
    {
      if (isCreationPending ? IDsCreatedPending.Add(iDAccount) : IDsCreatedPending.Remove(iDAccount))
        CountsCreatedPending[DatabaseAccounts.GetIndexSegment(iDAccount)] += isCreationPending ? 1 : -1;
    }

    void RetestCreations(IEnumerable<byte[]> iDsAccount)
    {
      foreach (byte[] iDAccount in iDsAccount.Where(ValuePendingByIDPaid.ContainsKey))
        SetCreationPending(iDAccount, Accounts.LoadAccountNext(iDAccount) == null);

      if (CountsCreatedPending.All(c => c == 0))
        return;

      HashSet<byte[]> iDsAccountSourceDropped = new(new EqualityComparerByteArray());

      for (int indexSegment = 0; indexSegment < COUNT_SEGMENTS; indexSegment += 1)
      {
        if (IsSegmentOpen(indexSegment, 0))
          continue;

        List<TXBToken> tXsCreatingNewestFirst = TXsByHash.Values
          .OrderByDescending(t => t.sequenceNumberTX)
          .Select(t => t.tX)
          .Where(t => GetIDsPaid(t).Any(id => IDsCreatedPending.Contains(id) && DatabaseAccounts.GetIndexSegment(id) == indexSegment)
            || DatabaseAccounts.GetIndexSegment(t.IDAccountSource) == indexSegment && CustomTokens.GetCountEntriesCreated(t) > 0)
          .ToList();

        foreach (TXBToken tX in tXsCreatingNewestFirst)
        {
          if (IsSegmentOpen(indexSegment, 0))
            break;

          RemoveTXFromIndexes(tX);
          iDsAccountSourceDropped.Add(tX.IDAccountSource);
        }
      }

      ReverifyAccounts(iDsAccountSourceDropped);
    }

    void EvictTXsOverCap()
    {
      while (CountBytesTXs > CountBytesMaxPool)
      {
        TXBToken tXEvicted = TXBundlesSortedByFee.Max.TXs[^1];

        RemoveTXFromIndexes(tXEvicted);

        ReverifyAccounts([tXEvicted.IDAccountSource]);
      }
    }

    void RebuildTXBundles(byte[] iDAccount)
    {
      List<TXBundle> tXBundles = TXsByIDAccountSource[iDAccount].tXBundles;

      List<TXBundle> tXBundlesRebuilt = tXBundles.ToList();

      tXBundles.Clear();

      foreach (TXBundle tXBundle in tXBundlesRebuilt)
        TXBundlesSortedByFee.Remove(tXBundle);

      foreach (TXBToken tX in tXBundlesRebuilt.SelectMany(b => b.TXs).Where(t => TXsByHash.ContainsKey(t.Hash)))
        InsertTXInTXBundlesSortedByFee(tX);

      if (tXBundles.Count == 0)
        TXsByIDAccountSource.Remove(iDAccount);
    }

    void InsertTX(TXBToken tX, string iPPeerRelaying, bool isFromBlockRolledBack)
    {
      CountBytesTXs += tX.CountBytes;

      foreach ((byte[] iD, long value) in GetOutputsPaid(tX))
        ValuePendingByIDPaid[iD] = ValuePendingByIDPaid.GetValueOrDefault(iD) + value;

      CountsCreatedPending[DatabaseAccounts.GetIndexSegment(tX.IDAccountSource)] += CustomTokens.GetCountEntriesCreated(tX);

      if (!isFromBlockRolledBack)
      {
        TXsByHash.Add(tX.Hash, (tX, SequenceNumberTX++, iPPeerRelaying));
        return;
      }

      TXsByHash.Add(tX.Hash, (tX, --SequenceNumberTXLowest, iPPeerRelaying));

      if (!TXsByIDAccountSource.TryGetValue(tX.IDAccountSource, out (List<TXBundle> tXBundles, Account account) accountInPool))
        accountInPool = (new List<TXBundle>(), null);

      accountInPool.tXBundles.Insert(0, new TXBundle(tX, SequenceNumberTXLowest));

      TXsByIDAccountSource[tX.IDAccountSource] = accountInPool;
    }

    internal void RemoveTXs(Block block)
    {
      foreach (TX tXConfirmed in block.TXs)
        if (TXsByHash.TryGetValue(tXConfirmed.Hash, out (TXBToken tX, int sequenceNumberTX, string iPPeerRelaying) tXsByHashItem))
          RemoveTXFromIndexes(tXsByHashItem.tX);

      CountsEntriesNext = null;

      int indexSegmentSweepNext = Accounts.GetIndexSegmentSweepNext();
      Func<byte[], bool> isInSweepNext = iD => DatabaseAccounts.GetIndexSegment(iD) == indexSegmentSweepNext;

      HashSet<byte[]> iDsAccountReverified = new(
        TXsByIDAccountSource.Keys.Where(isInSweepNext),
        new EqualityComparerByteArray());

      iDsAccountReverified.UnionWith(block.TXs.Cast<TXBToken>().SelectMany(t => t.EnumerateIDsAccount()));

      HashSet<string> namesRegistered = block.TXs.Cast<TXBToken>().Select(t => t.GetIssuanceCreated()?.GetName()).Where(n => n != null).ToHashSet();

      iDsAccountReverified.UnionWith(TXsByHash.Values
        .Select(t => t.tX)
        .Where(t => t.GetOutputCustomToken() is TXOutputCustomToken tXOutput
          && (iDsAccountReverified.Contains(tXOutput.IDAccount) || isInSweepNext(tXOutput.IDAccount))
          || t.EnumerateAcceptancesOffer().Any(o => iDsAccountReverified.Contains(o.IDAccountOffering) || isInSweepNext(o.IDAccountOffering))
          || t.GetIssuanceCreated() is Issuance issuance && namesRegistered.Contains(issuance.GetName()))
        .Select(t => t.IDAccountSource)
        .ToList());

      iDsAccountReverified.UnionWith(Accounts.GetCreditsNext().Select(c => c.iDAccount));
      iDsAccountReverified.UnionWith(RemoveTXsHeightInvalid(block.Header.Height + 1));

      ReverifyAccounts(iDsAccountReverified);

      RetestCreations(IDsCreatedPending
        .Concat(iDsAccountReverified)
        .Concat(ValuePendingByIDPaid.Keys.Where(isInSweepNext))
        .ToList());
    }

    List<byte[]> RemoveTXsHeightInvalid(int heightBlockNext)
    {
      List<TXBToken> tXsInvalid = TXsByHash.Values
        .Select(t => t.tX)
        .Where(t => !t.IsHeightValid(heightBlockNext))
        .ToList();

      foreach (TXBToken tX in tXsInvalid)
        RemoveTXFromIndexes(tX);

      return tXsInvalid.Select(t => t.IDAccountSource).ToList();
    }

    void ReverifyAccounts(IEnumerable<byte[]> iDsAccount)
    {
      foreach (byte[] iDAccount in iDsAccount)
      {
        if (!TXsByIDAccountSource.TryGetValue(iDAccount, out (List<TXBundle> tXBundles, Account account) accountInPool))
          continue;

        List<TXBToken> tXsInPool = accountInPool.tXBundles.SelectMany(b => b.TXs).Where(t => TXsByHash.ContainsKey(t.Hash)).ToList();

        Account account = Accounts.LoadAccountNext(iDAccount) ?? new Account { ID = iDAccount };

        bool isChainBroken = false;

        foreach (TXBToken tX in tXsInPool)
        {
          if (!isChainBroken &&
            !(tX.HeightAccountCreated == account.HeightAccountCreated && tX.Nonce < account.Nonce))
            try
            {
              VerifyAccountsOther(tX, account);
              account.SpendTX(tX, CustomTokensPrecedenceNone);
              continue;
            }
            catch (ProtocolException)
            {
              isChainBroken = true;
            }

          RemoveTXFromIndexes(tX);
        }

        TXsByIDAccountSource[iDAccount] = (accountInPool.tXBundles, account);

        RebuildTXBundles(iDAccount);
      }
    }

    void RemoveTXFromIndexes(TXBToken tX)
    {
      TXsByHash.Remove(tX.Hash);

      CountBytesTXs -= tX.CountBytes;

      CountsCreatedPending[DatabaseAccounts.GetIndexSegment(tX.IDAccountSource)] -= CustomTokens.GetCountEntriesCreated(tX);

      foreach ((byte[] iD, long value) in GetOutputsPaid(tX))
        if ((ValuePendingByIDPaid[iD] -= value) == 0)
        {
          ValuePendingByIDPaid.Remove(iD);
          SetCreationPending(iD, isCreationPending: false);
        }
    }

    void InsertTXInTXBundlesSortedByFee(TXBToken tX)
    {
      TXBundle tXBundle = new(tX, TXsByHash[tX.Hash].sequenceNumberTX);

      List<TXBundle> tXBundles = TXsByIDAccountSource[tX.IDAccountSource].tXBundles;

      while (tXBundles.Count > 0 && tXBundles[^1].FeePerByte <= tXBundle.FeePerByte)
      {
        TXBundle tXBundlePrevious = tXBundles[^1];

        TXBundlesSortedByFee.Remove(tXBundlePrevious);
        tXBundles.RemoveAt(tXBundles.Count - 1);

        tXBundlePrevious.TXs.AddRange(tXBundle.TXs);

        tXBundlePrevious.Fee += tXBundle.Fee;
        tXBundlePrevious.CountBytes += tXBundle.CountBytes;
        tXBundlePrevious.FeePerByte = (double)tXBundlePrevious.Fee / tXBundlePrevious.CountBytes;

        tXBundle = tXBundlePrevious;
      }

      TXBundlesSortedByFee.Add(tXBundle);
      tXBundles.Add(tXBundle);
    }

    internal double GetFeePerByteMin()
    {
      if (CountBytesTXs <= CountBytesMaxPool - SIZE_BLOCK_MAX)
        return 0;

      return TXBundlesSortedByFee.Max.FeePerByte + FEE_PER_BYTE_INCREMENT;
    }

    internal double GetFeePerByteBlockNext()
    {
      long countBytes = 0;

      foreach (TXBundle tXBundle in TXBundlesSortedByFee)
      {
        countBytes += tXBundle.CountBytes;

        if (countBytes > SIZE_BLOCK_MAX)
          return tXBundle.FeePerByte + FEE_PER_BYTE_INCREMENT;
      }

      return 0;
    }

    internal IEnumerable<TXBToken> GetTXsRanked()
    {
      foreach (TXBundle tXBundle in TXBundlesSortedByFee)
        foreach (TXBToken tX in tXBundle.TXs)
          yield return tX;
    }

    internal List<TX> GetTXs(int countBytesMax)
    {
      List<TX> tXs = new();
      int countBytesCurrent = 0;

      foreach (TXBToken tX in GetTXsRanked())
      {
        if (countBytesCurrent + tX.CountBytes > countBytesMax)
          return tXs;

        tXs.Add(tX);

        countBytesCurrent += tX.CountBytes;
      }

      return tXs;
    }
  }
}