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

    int[] CountsAccountNext;

    long CountAccountsMaxNext;

    int CountAtomicSwapsPending;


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

      foreach (IGrouping<int, byte[]> iDsCreatedSegment in iDsCreated.GroupBy(DatabaseAccounts.GetIndexSegment))
        if (!IsSegmentOpen(iDsCreatedSegment.Key, iDsCreatedSegment.Count()))
          throw new ProtocolException(
            $"TX {tXBToken.Hash.ToHexString()} pays to {string.Join(", ", iDsCreatedSegment.Select(id => id.BinaryToBase58Check()))}, " +
            $"whose segment {iDsCreatedSegment.Key} accepts no new accounts at the moment. Ask the receiver for a different address.");

      TXBToken tXAtomicSwapEvicted = null;

      if (tXBToken.TXOutputs.Any(o => o is TXOutputAtomicSwap) &&
        Accounts.CountAtomicSwaps() + CountAtomicSwapsPending >= TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX)
      {
        tXAtomicSwapEvicted = GetTXsAtomicSwapCheapestFirst()
          .FirstOrDefault(t => !t.IDAccountSource.IsAllBytesEqual(tXBToken.IDAccountSource));

        if (tXAtomicSwapEvicted == null ||
          tXBToken.Fee < tXAtomicSwapEvicted.Fee + FEE_PER_BYTE_INCREMENT * tXBToken.CountBytes)
          throw new ProtocolException(
            $"TX {tXBToken.Hash.ToHexString()} does not outbid the cheapest pending atomic swap TX by the fee increment " +
            $"within the limit of {TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX} live atomic swaps.");
      }

      accountInPool.account.SpendTX(tXBToken);

      TXsByIDAccountSource[tXBToken.IDAccountSource] = accountInPool;

      if (tXAtomicSwapEvicted != null)
      {
        RemoveTXFromIndexes(tXAtomicSwapEvicted);
        ReverifyAccounts(new[] { tXAtomicSwapEvicted.IDAccountSource });

        iDsCreated = GetIDsCreated(tXBToken);
      }

      InsertTX(tXBToken, iPPeerRelaying, isFromBlockRolledBack: false);

      foreach (byte[] iDCreated in iDsCreated)
        SetCreationPending(iDCreated, isCreationPending: true);

      InsertTXInTXBundlesSortedByFee(tXBToken);

      EvictTXsOverCap();

      if (!TXsByHash.ContainsKey(tXBToken.Hash))
        throw new ProtocolException($"TX {tXBToken.Hash.ToHexString()} ranks too low for the full pool.");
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

      CountsAccountNext = null;

      ReverifyAccounts(TXsByIDAccountSource.Keys.ToList());

      RetestCreations(ValuePendingByIDPaid.Keys.ToList());

      RetestAtomicSwaps();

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
      CountsAccountNext = null;
      CountAtomicSwapsPending = 0;
      CountBytesTXs = 0;
      SequenceNumberTX = 0;
      SequenceNumberTXLowest = 0;
    }

    static IEnumerable<(byte[] iD, long value)> GetOutputsPaid(TXBToken tX)
    {
      foreach (TXOutput tXOutput in tX.TXOutputs)
        if (tXOutput is TXOutputP2PKH tXOutputP2PKH && tXOutputP2PKH.Value > 0)
          yield return (tXOutputP2PKH.IDAccount, tXOutputP2PKH.Value);
        else if (tXOutput is TXOutputAtomicSwap tXOutputAtomicSwap)
          yield return (tXOutputAtomicSwap.IDAtomicSwap, tXOutputAtomicSwap.Value);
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

    bool IsSegmentOpen(int indexSegment, int countAccountsCreated)
    {
      LoadCountsNextIfMissing();

      return CountsAccountNext[indexSegment] + CountsCreatedPending[indexSegment] + countAccountsCreated <= CountAccountsMaxNext;
    }

    void LoadCountsNextIfMissing()
    {
      if (CountsAccountNext == null)
        (CountsAccountNext, CountAccountsMaxNext) = Accounts.LoadCountsAccountsPerSegmentNext();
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

      if (IDsCreatedPending.Count == 0)
        return;

      HashSet<byte[]> iDsAccountSourceDropped = new(new EqualityComparerByteArray());

      for (int indexSegment = 0; indexSegment < COUNT_SEGMENTS; indexSegment += 1)
      {
        if (IsSegmentOpen(indexSegment, 0))
          continue;

        List<TXBToken> tXsCreatingNewestFirst = TXsByHash.Values
          .OrderByDescending(t => t.sequenceNumberTX)
          .Select(t => t.tX)
          .Where(t => GetIDsPaid(t).Any(id => IDsCreatedPending.Contains(id) && DatabaseAccounts.GetIndexSegment(id) == indexSegment))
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

    void RetestAtomicSwaps()
    {
      int countAtomicSwapsLive = Accounts.CountAtomicSwaps();

      if (countAtomicSwapsLive + CountAtomicSwapsPending <= TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX)
        return;

      HashSet<byte[]> iDsAccountSourceDropped = new(new EqualityComparerByteArray());

      foreach (TXBToken tX in GetTXsAtomicSwapCheapestFirst().ToList())
      {
        if (countAtomicSwapsLive + CountAtomicSwapsPending <= TXOutputAtomicSwap.COUNT_ATOMIC_SWAPS_MAX)
          break;

        RemoveTXFromIndexes(tX);
        iDsAccountSourceDropped.Add(tX.IDAccountSource);
      }

      ReverifyAccounts(iDsAccountSourceDropped);
    }

    IEnumerable<TXBToken> GetTXsAtomicSwapCheapestFirst()
    {
      return TXsByHash.Values
        .OrderBy(t => t.tX.Fee)
        .ThenByDescending(t => t.sequenceNumberTX)
        .Select(t => t.tX)
        .Where(t => t.TXOutputs.Any(o => o is TXOutputAtomicSwap));
    }

    void EvictTXsOverCap()
    {
      while (CountBytesTXs > CountBytesMaxPool)
      {
        TXBundle tXBundleLast = TXBundlesSortedByFee.Max;
        TXBToken tXEvicted = tXBundleLast.TXs[^1];

        RemoveTXFromIndexes(tXEvicted);

        TXsByIDAccountSource[tXEvicted.IDAccountSource].account.ReverseSpendTX(tXEvicted);

        RebuildTXBundles(tXBundleLast);
      }
    }

    void RebuildTXBundles(TXBundle tXBundleFirst)
    {
      List<TXBundle> tXBundles = TXsByIDAccountSource[tXBundleFirst.IDAccountSource].tXBundles;

      int index = tXBundles.IndexOf(tXBundleFirst);

      List<TXBundle> tXBundlesRebuilt = tXBundles.GetRange(index, tXBundles.Count - index);

      tXBundles.RemoveRange(index, tXBundlesRebuilt.Count);

      foreach (TXBundle tXBundle in tXBundlesRebuilt)
        TXBundlesSortedByFee.Remove(tXBundle);

      foreach (TXBToken tX in tXBundlesRebuilt.SelectMany(b => b.TXs).Where(t => TXsByHash.ContainsKey(t.Hash)))
        InsertTXInTXBundlesSortedByFee(tX);

      if (tXBundles.Count == 0)
        TXsByIDAccountSource.Remove(tXBundleFirst.IDAccountSource);
    }

    void InsertTX(TXBToken tX, string iPPeerRelaying, bool isFromBlockRolledBack)
    {
      CountBytesTXs += tX.CountBytes;
      CountAtomicSwapsPending += tX.TXOutputs.OfType<TXOutputAtomicSwap>().Count();

      foreach ((byte[] iD, long value) in GetOutputsPaid(tX))
        ValuePendingByIDPaid[iD] = ValuePendingByIDPaid.GetValueOrDefault(iD) + value;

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

      CountsAccountNext = null;

      int indexSegmentSweepNext = Accounts.GetIndexSegmentSweepNext();
      Func<byte[], bool> isInSweepNext = iD => DatabaseAccounts.GetIndexSegment(iD) == indexSegmentSweepNext;

      HashSet<byte[]> iDsAccountReverified = new(
        TXsByIDAccountSource.Keys.Where(isInSweepNext),
        new EqualityComparerByteArray());

      foreach (TXBToken tX in block.TXs)
      {
        iDsAccountReverified.Add(tX.IDAccountSource);

        foreach (TXOutputP2PKH tXOutput in tX.TXOutputs.OfType<TXOutputP2PKH>())
          iDsAccountReverified.Add(tXOutput.IDAccount);
      }

      iDsAccountReverified.UnionWith(RemoveTXsHeightInvalid(block.Header.Height + 1));

      ReverifyAccounts(iDsAccountReverified);

      RetestCreations(IDsCreatedPending
        .Concat(iDsAccountReverified)
        .Concat(ValuePendingByIDPaid.Keys.Where(isInSweepNext))
        .ToList());

      RetestAtomicSwaps();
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
              account.SpendTX(tX);
              continue;
            }
            catch (ProtocolException)
            {
              isChainBroken = true;
            }

          RemoveTXFromIndexes(tX);
        }

        TXsByIDAccountSource[iDAccount] = (accountInPool.tXBundles, account);

        RebuildTXBundles(accountInPool.tXBundles[0]);
      }
    }

    void RemoveTXFromIndexes(TXBToken tX)
    {
      TXsByHash.Remove(tX.Hash);

      CountBytesTXs -= tX.CountBytes;
      CountAtomicSwapsPending -= tX.TXOutputs.OfType<TXOutputAtomicSwap>().Count();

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