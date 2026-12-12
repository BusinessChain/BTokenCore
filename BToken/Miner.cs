using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class Miner
  {
    BlockchainBToken Blockchain;
    Blockchain BlockchainParent;
    Network NetworkParent;
    internal Anchorer AnchorerParent;
    internal HashSet<byte[]> IDsAccountCoinbase = new(new EqualityComparerByteArray());

    const int SECONDS_PERIOD_BUDGET = 600;
    const int SECONDS_RETRY_ROUND = 1;
    const int SECONDS_TEMPLATE_REFRESH = 30;

    Timer TimerMining;
    long Budget;
    uint NonceBlockNext;
    int HeightTipParentRound = -1;
    byte[] HashTipRound;
    int CountAnchorsRound;
    long FeeAnchor;
    Dictionary<byte[], long> BalancesRevenue;
    string KeyPublicExtended;
    byte[] IDAccountMain;
    uint IndexDerivationNext;
    string ReasonIdle;
    string ReasonStop;

    const string REASON_IDLE_BITCOIN_BEHIND = "bitcoinBehind";
    const string REASON_IDLE_BITCOIN_NO_PEER = "bitcoinNoPeer";
    const string REASON_IDLE_ACCOUNTS_BEHIND = "accountsBehind";
    const string REASON_IDLE_COINBASE_ACCOUNT_MISSING = "coinbaseAccountMissing";
    const string REASON_IDLE_BLOCK_CREATION_FAILED = "blockCreationFailed";
    const string REASON_IDLE_FUNDS_INSUFFICIENT = "fundsInsufficient";
    const string REASON_IDLE_FUNDS_LOCKED = "fundsLocked";
    const string REASON_STOP_ERROR = "error";
    internal const string REASON_STOP_WITHDRAWAL = "withdrawal";

    const string ID_BUDGET = "budget";
    const string ID_KEY_PUBLIC_EXTENDED = "keyPublicExtended";
    const string NAME_FIELD_INDEX_DERIVATION_NEXT = "indexDerivationNext";
    const string NAME_FIELD_IS_MINING = "isMining";
    const string NAME_FIELD_IDS_ACCOUNT = "iDsAccount";
    const string NAME_FIELD_HASH_TX = "hashTX";
    const string NAME_FIELD_INDEX = "index";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_ID_ACCOUNT = "iDAccount";
    const string NAME_FIELD_VALUE = "value";
    const string NAME_FIELD_HEIGHT_SPENT = "heightSpent";

    ILiteCollection<BsonDocument> SettingsStored;
    ILiteCollection<BsonDocument> CreditsStored;


    internal Miner(BlockchainBToken blockchain, Blockchain blockchainParent, Network networkParent)
    {
      Blockchain = blockchain;
      BlockchainParent = blockchainParent;
      NetworkParent = networkParent;
      AnchorerParent = blockchainParent.CreateAnchorer(networkParent);
      NonceBlockNext = (uint)Random.Shared.Next();

      SettingsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("settingsMiner");
      CreditsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("creditsMiner");

      if (SettingsStored.FindById(ID_KEY_PUBLIC_EXTENDED) is BsonDocument documentKey)
      {
        KeyPublicExtended = documentKey[ID_KEY_PUBLIC_EXTENDED].AsString;
        IDAccountMain = Crypto.ComputeHash160(Crypto.DecodeKeyPublicExtended(KeyPublicExtended).keyPublic);
        IndexDerivationNext = (uint)documentKey[NAME_FIELD_INDEX_DERIVATION_NEXT].AsInt64;
        IDsAccountCoinbase.UnionWith(documentKey[NAME_FIELD_IDS_ACCOUNT].AsArray.Select(iDAccount => iDAccount.AsBinary));
      }

      if (SettingsStored.FindById(ID_BUDGET) is BsonDocument budget)
        Budget = budget["budget"].AsInt64;

      blockchain.MinerBToken = this;

      blockchainParent.OnBlockInserted += HandleParentTip;
      blockchain.OnBlockInsertedInTransaction += InsertCredits;
      blockchain.OnBlockRolledBackInTransaction += RollBackCredits;
      blockchain.OnBlockInserted += block =>
      {
        BalancesRevenue = null;
        ScheduleReanchor(block.Header.Hash);
      };
      blockchain.OnBlockRolledBack += block =>
      {
        BalancesRevenue = null;
        ScheduleReanchor(block.Header.HashPrevious);
      };
    }

    void InsertCredits(Block block)
    {
      int height = block.Header.Height;

      HashSet<byte[]> iDsAccountDebited = new(
        block.TXs.Skip(1).Cast<TXBToken>().Select(t => t.IDAccountSource).Where(IsAccountTracked),
        new EqualityComparerByteArray());

      SetHeightSpent(CreditsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_SPENT, 0)).Where(c => iDsAccountDebited.Contains(c[NAME_FIELD_ID_ACCOUNT].AsBinary)), height);

      foreach (TXBToken tX in block.TXs.Cast<TXBToken>())
        for (int i = 0; i < tX.TXOutputs.Count; i++)
          if (tX.TXOutputs[i] is TXOutputP2PKH tXOutput && tXOutput.Value > 0 && IsAccountTracked(tXOutput.IDAccount))
            CreditsStored.Insert(new BsonDocument
            {
              [NAME_FIELD_HASH_TX] = tX.Hash,
              [NAME_FIELD_INDEX] = i,
              [NAME_FIELD_HASH_BLOCK] = block.Header.Hash,
              [NAME_FIELD_ID_ACCOUNT] = tXOutput.IDAccount,
              [NAME_FIELD_VALUE] = tXOutput.Value,
              [NAME_FIELD_HEIGHT] = height,
              [NAME_FIELD_HEIGHT_SPENT] = 0
            });

      CreditsStored.DeleteMany(Query.Between(NAME_FIELD_HEIGHT_SPENT, 1, height - COUNT_MAX_BLOCKS_STORED));
    }

    bool IsAccountTracked(byte[] iDAccount)
    {
      return IDsAccountCoinbase.Contains(iDAccount) || IDAccountMain?.IsAllBytesEqual(iDAccount) == true;
    }

    void RollBackCredits(Block block)
    {
      int height = block.Header.Height;

      CreditsStored.DeleteMany(Query.EQ(NAME_FIELD_HEIGHT, height));

      SetHeightSpent(CreditsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_SPENT, height)), 0);
    }

    void SetHeightSpent(IEnumerable<BsonDocument> credits, int heightSpent)
    {
      foreach (BsonDocument credit in credits.ToList())
      {
        credit[NAME_FIELD_HEIGHT_SPENT] = heightSpent;
        CreditsStored.Update(credit);
      }
    }

    byte[] DeriveIDAccountCoinbase()
    {
      if (KeyPublicExtended == null || !Blockchain.TXPool.IsAnySegmentOpen())
        return null;

      (byte[] chainCode, byte[] keyPublic) = Crypto.DecodeKeyPublicExtended(KeyPublicExtended);

      while (IndexDerivationNext < COUNT_SEGMENTS)
        if (Crypto.DeriveKeyPublicChild(chainCode, keyPublic, IndexDerivationNext++) is byte[] keyPublicChild
          && Crypto.ComputeHash160(keyPublicChild) is byte[] iDAccount
          && Blockchain.TXPool.CanReceive(iDAccount))
        {
          IDsAccountCoinbase.Add(iDAccount);
          StoreKeyPublicExtended();

          return iDAccount;
        }

      return null;
    }

    void StoreKeyPublicExtended()
    {
      SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_KEY_PUBLIC_EXTENDED,
        [ID_KEY_PUBLIC_EXTENDED] = KeyPublicExtended,
        [NAME_FIELD_INDEX_DERIVATION_NEXT] = (long)IndexDerivationNext,
        [NAME_FIELD_IDS_ACCOUNT] = new BsonArray(IDsAccountCoinbase.Select(iDAccount => new BsonValue(iDAccount)))
      });
    }

    Dictionary<byte[], long> LoadBalancesRevenue()
    {
      if (BalancesRevenue == null && Blockchain.Synchronizer.IsAccountsAtTip())
        BalancesRevenue = IDsAccountCoinbase
          .Select(hash160 => (hash160, account: Blockchain.GetAccount(hash160)))
          .Where(revenue => revenue.account != null)
          .ToDictionary(revenue => revenue.hash160, revenue => revenue.account.Balance, new EqualityComparerByteArray());

      return BalancesRevenue;
    }

    internal Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<byte[], long> balancesRevenue = LoadBalancesRevenue();
      List<BsonDocument> creditsUnspent = CreditsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_SPENT, 0)).ToList();

      return new Dictionary<string, object>
      {
        ["isMining"] = TimerMining != null,
        ["budget"] = Budget,
        ["feeAnchor"] = FeeAnchor,
        ["costAnchor"] = AnchorerParent.GetCostAnchor(FeeAnchor),
        ["reasonIdle"] = ReasonIdle,
        ["reasonStop"] = ReasonStop,
        ["keyPublicExtended"] = KeyPublicExtended,
        ["revenue"] = balancesRevenue?.Values.Sum(),
        ["blockReward"] = GetBlockReward(Blockchain.GetHeight() + 1),
        ["countSegments"] = COUNT_SEGMENTS,
        ["accountsRevenue"] = balancesRevenue?.Select(balance => new Dictionary<string, object>
        {
          ["address"] = balance.Key.BinaryToBase58Check(),
          ["balance"] = balance.Value,
          ["credits"] = GetCredits(creditsUnspent, balance.Key)
        }).ToList(),
        ["creditsMain"] = IDAccountMain == null ? null : GetCredits(creditsUnspent, IDAccountMain)
      };
    }

    static List<Dictionary<string, object>> GetCredits(List<BsonDocument> credits, byte[] iDAccount)
    {
      return credits
        .Where(c => c[NAME_FIELD_ID_ACCOUNT].AsBinary.IsAllBytesEqual(iDAccount))
        .Select(c => new Dictionary<string, object>
        {
          ["hashTX"] = c[NAME_FIELD_HASH_TX].AsBinary.ToHexString(),
          ["index"] = c[NAME_FIELD_INDEX].AsInt32,
          ["hashBlock"] = c[NAME_FIELD_HASH_BLOCK].AsBinary.ToHexString(),
          ["value"] = c[NAME_FIELD_VALUE].AsInt64
        })
        .ToList();
    }

    internal void PruneBlocksMinedAwaitingAnchor(int heightParent)
    {
      ILiteCollection<BsonDocument> blocksAwaitingAnchor = Blockchain.BlocksAwaitingInsertion.BlocksAwaitingAnchor;
      BsonExpression queryPruned = Query.And(
        Query.EQ(PoolBlocksAwaitingInsertion.NAME_FIELD_KIND, PoolBlocksAwaitingInsertion.KIND_MINED),
        Query.LTE(PoolBlocksAwaitingInsertion.NAME_FIELD_LOCK_TIME_ANCHOR, heightParent - BITCOIN_REORG_MARGIN));

      AnchorerParent.DeleteAnchorsUnsent(blocksAwaitingAnchor.Find(queryPruned).Select(d => d[NAME_FIELD_ID].AsBinary).ToList());
      blocksAwaitingAnchor.DeleteMany(queryPruned);
    }

    internal void StartMining(long budget, string keyPublicExtended)
    {
      if (budget <= 0)
        throw new ProtocolException($"Budget {budget} must be above zero.", "budget");

      if (keyPublicExtended != KeyPublicExtended)
      {
        try
        {
          IDAccountMain = Crypto.ComputeHash160(Crypto.DecodeKeyPublicExtended(keyPublicExtended).keyPublic);
        }
        catch (FormatException exception)
        {
          throw new ProtocolException(exception.Message, ID_KEY_PUBLIC_EXTENDED);
        }

        KeyPublicExtended = keyPublicExtended;
        IndexDerivationNext = 0;
        IDsAccountCoinbase = new(new EqualityComparerByteArray());
        BalancesRevenue = null;
        StoreKeyPublicExtended();
      }

      Budget = budget;

      StoreBudget(isMining: true);

      FeeAnchor = AnchorerParent.GetFeeAnchorMin();
      ReasonIdle = null;
      ReasonStop = null;

      if (TimerMining != null)
        return;

      TimerMining = new Timer(
        _ => Blockchain.RunLocked(() => RunTimer(() => MineBlock(0))),
        null,
        0,
        Timeout.Infinite);
    }

    internal void StopMining(string reasonStop)
    {
      TimerMining?.Dispose();
      TimerMining = null;
      ReasonIdle = null;
      ReasonStop = reasonStop;

      StoreBudget(isMining: false);
    }

    void StoreBudget(bool isMining)
    {
      SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_BUDGET,
        ["budget"] = Budget,
        [NAME_FIELD_IS_MINING] = isMining
      });
    }

    internal void ResumeMining()
    {
      if (SettingsStored.FindById(ID_BUDGET) is BsonDocument budget
        && budget.TryGetValue(NAME_FIELD_IS_MINING, out BsonValue isMining)
        && isMining.AsBoolean)
        StartMining(Budget, KeyPublicExtended);
    }

    internal bool IsMining()
    {
      return TimerMining != null;
    }

    void HandleParentTip(Block blockParent)
    {
      if (TimerMining == null || blockParent.Header.HeaderNext != null)
        return;

      int heightParentTip = blockParent.Header.Height;

      if (HeightTipParentRound == heightParentTip - 1)
        if (AnchorerParent.CountAnchorsMissed(DateTime.UtcNow.AddSeconds(-SECONDS_TEMPLATE_REFRESH)) > 0)
          FeeAnchor += AnchorerParent.GetStepFeeRaise();
        else
          FeeAnchor = Math.Max(AnchorerParent.GetFeeAnchorMin(), FeeAnchor - AnchorerParent.GetStepFeeDecrease());

      int countAnchorsMissed = AnchorerParent.CountAnchorsMissed(DateTime.MaxValue);

      if (countAnchorsMissed > 0 || ReasonIdle == REASON_IDLE_FUNDS_LOCKED)
        RunTimer(() => MineBlock(countAnchorsMissed));
    }

    void ScheduleReanchor(byte[] hashTip)
    {
      if (BlockchainParent.GetHeight() == HeightTipParentRound
        && !hashTip.IsAllBytesEqual(HashTipRound))
        TimerMining?.Change(0, Timeout.Infinite);
    }

    void RunTimer(Action action)
    {
      if (TimerMining == null)
        return;

      try
      {
        action();
      }
      catch (Exception exception)
      {
        StopMining($"{REASON_STOP_ERROR}: {exception.Message}");
        return;
      }

      double millisecondsDelay = SECONDS_RETRY_ROUND * 1000;

      if (ReasonIdle is not (REASON_IDLE_BITCOIN_BEHIND or REASON_IDLE_BITCOIN_NO_PEER or REASON_IDLE_ACCOUNTS_BEHIND))
      {
        double millisecondsDelayMean = (double)AnchorerParent.GetCostAnchor(FeeAnchor) * SECONDS_PERIOD_BUDGET * 1000 / Budget;
        millisecondsDelay = -millisecondsDelayMean * Math.Log(1 - Random.Shared.NextDouble());
      }

      TimerMining?.Change((long)Math.Min(millisecondsDelay, uint.MaxValue - 1), Timeout.Infinite);
    }

    internal void MineBlock(int countAnchorsMissed)
    {
      if (!BlockchainParent.IsBlockTipAtHeaderTip())
      {
        ReasonIdle = REASON_IDLE_BITCOIN_BEHIND;
        return;
      }

      if (!NetworkParent.IsPeerConnected())
      {
        ReasonIdle = REASON_IDLE_BITCOIN_NO_PEER;
        return;
      }

      if (!Blockchain.Synchronizer.IsAccountsAtTip())
      {
        ReasonIdle = REASON_IDLE_ACCOUNTS_BEHIND;
        return;
      }

      if ((IDsAccountCoinbase.FirstOrDefault(Blockchain.TXPool.IsAccountExistingNext) ?? IDsAccountCoinbase.FirstOrDefault(Blockchain.TXPool.CanReceive) ?? DeriveIDAccountCoinbase()) is not byte[] iDAccountCoinbase)
      {
        ReasonIdle = REASON_IDLE_COINBASE_ACCOUNT_MISSING;
        return;
      }

      Block block;

      try
      {
        block = Blockchain.CreateBlockNext(iDAccountCoinbase);
      }
      catch (ProtocolException)
      {
        ReasonIdle = REASON_IDLE_BLOCK_CREATION_FAILED;
        return;
      }

      Header header = block.Header;

      int heightParent = BlockchainParent.GetHeight();

      if (heightParent != HeightTipParentRound)
        CountAnchorsRound = 0;

      bool isReanchor = CountAnchorsRound > 0 && !header.HashPrevious.IsAllBytesEqual(HashTipRound);
      int countAnchors = isReanchor ? CountAnchorsRound : Math.Max(1, countAnchorsMissed);

      if (AnchorerParent.IsAnchorUnsentPending())
        FeeAnchor += AnchorerParent.GetStepFeeRaise();

      int countAnchorsSent = 0;

      while (countAnchorsSent < countAnchors && TryAnchorBlock(block, FeeAnchor))
        countAnchorsSent++;

      if (countAnchorsSent == 0)
      {
        ReasonIdle = AnchorerParent.IsAnchorUnconfirmed() ? REASON_IDLE_FUNDS_LOCKED : REASON_IDLE_FUNDS_INSUFFICIENT;
        return;
      }

      ReasonIdle = null;
      HeightTipParentRound = heightParent;
      HashTipRound = header.HashPrevious;

      if (!isReanchor)
        CountAnchorsRound += countAnchorsSent;
    }

    bool TryAnchorBlock(Block block, long fee)
    {
      block.Header.Nonce = NonceBlockNext++;
      block.Header.ComputeHash();

      TXOutputTokenAnchor anchorToken = new()
      {
        IDToken = Blockchain.IDToken,
        HashBlockPreviousReferenced = block.Header.HashPrevious,
        HashBlockReferenced = block.Header.Hash
      };

      if (!AnchorerParent.TryCreateTXAnchor(anchorToken, fee, Budget))
        return false;

      block.Serialize();
      BsonDocument documentBlock = PoolBlocksAwaitingInsertion.CreateDocumentBlockAwaitingAnchor(block, PoolBlocksAwaitingInsertion.KIND_MINED);
      documentBlock[PoolBlocksAwaitingInsertion.NAME_FIELD_LOCK_TIME_ANCHOR] = BlockchainParent.GetHeight();
      Blockchain.BlocksAwaitingInsertion.BlocksAwaitingAnchor.Upsert(documentBlock);

      return true;
    }
  }
}
