using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class Miner
  {
    BlockchainBToken Blockchain;
    Blockchain BlockchainParent;
    Network NetworkParent;
    NetworkBToken NetworkBToken;
    internal Anchorer AnchorerParent;
    internal Wallet Wallet;

    const int SECONDS_PERIOD_BUDGET = 600;
    const int SECONDS_TEMPLATE_REFRESH = 30;

    Timer TimerMining;
    long Budget;
    uint NonceBlockNext;
    int HeightTipParentRound = -1;
    byte[] HashTipRound;
    int CountAnchorsRound;
    long FeeAnchor;
    Dictionary<byte[], long> BalancesRevenue;

    const string ID_WITHDRAWAL_AUTO = "withdrawalAuto";
    const string ID_BUDGET = "budget";
    const string NAME_FIELD_HASH_TX = "hashTX";
    const string NAME_FIELD_INDEX = "index";
    const string NAME_FIELD_HASH_BLOCK = "hashBlock";
    const string NAME_FIELD_ID_ACCOUNT = "iDAccount";
    const string NAME_FIELD_VALUE = "value";
    const string NAME_FIELD_HEIGHT_SPENT = "heightSpent";
    const string NAME_FIELD_LOCK_TIME_ANCHOR = "lockTimeAnchor";

    ILiteCollection<BsonDocument> SettingsStored;
    ILiteCollection<BsonDocument> CreditsStored;
    internal ILiteCollection<BsonDocument> CanisterBlocksMinedAwaitingAnchor;
    byte[] IDAccountWithdrawalAuto;
    long FeeWithdrawalAuto;
    long? LevelWithdrawalAuto;


    internal Miner(BlockchainBToken blockchain, NetworkBToken networkBToken, Blockchain blockchainParent, Network networkParent)
    {
      Blockchain = blockchain;
      NetworkBToken = networkBToken;
      BlockchainParent = blockchainParent;
      NetworkParent = networkParent;
      AnchorerParent = blockchainParent.CreateAnchorer(networkParent);
      Wallet = new Wallet(blockchain.NameToken);
      Wallet.AddKeys(CreateKeysCoveringSegments());
      NonceBlockNext = (uint)Random.Shared.Next();

      SettingsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("settingsMiner");
      CreditsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("creditsMiner");
      CanisterBlocksMinedAwaitingAnchor = blockchain.LiteDatabase.GetCollection<BsonDocument>("canisterBlocksMinedAwaitingAnchor");

      if (SettingsStored.FindById(ID_WITHDRAWAL_AUTO) is BsonDocument withdrawalAuto)
      {
        IDAccountWithdrawalAuto = withdrawalAuto["address"].AsString.Base58CheckToBinary();
        FeeWithdrawalAuto = withdrawalAuto["fee"].AsInt64;
        LevelWithdrawalAuto = withdrawalAuto["level"].AsInt64;
      }

      if (SettingsStored.FindById(ID_BUDGET) is BsonDocument budget)
        Budget = budget["budget"].AsInt64;

      blockchain.MinerBToken = this;

      blockchainParent.OnBlockInserted += HandleParentTip;
      blockchain.OnBlockInsertedInTransaction += block =>
      {
        CanisterBlocksMinedAwaitingAnchor.Delete(block.Header.Hash);
        InsertCredits(block);
      };
      blockchain.OnBlockRolledBackInTransaction += RollBackCredits;
      blockchain.OnBlockInserted += block =>
      {
        BalancesRevenue = null;
        TryWithdrawAuto();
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
        block.TXs.Skip(1).Cast<TXBToken>().Select(t => t.IDAccountSource).Where(Wallet.IsKeyOwned),
        new EqualityComparerByteArray());

      SetHeightSpent(CreditsStored.Find(Query.EQ(NAME_FIELD_HEIGHT_SPENT, 0)).Where(c => iDsAccountDebited.Contains(c[NAME_FIELD_ID_ACCOUNT].AsBinary)), height);

      foreach (TXBToken tX in block.TXs.Cast<TXBToken>())
        for (int i = 0; i < tX.TXOutputs.Count; i++)
          if (tX.TXOutputs[i] is TXOutputP2PKH tXOutput && tXOutput.Value > 0 && Wallet.IsKeyOwned(tXOutput.IDAccount))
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

    List<string> CreateKeysCoveringSegments()
    {
      HashSet<int> indexesCovered = Wallet.GetHash160sKey().Select(DatabaseAccounts.GetIndexSegment).ToHashSet();
      List<string> keysNew = [];

      while (indexesCovered.Count < COUNT_SEGMENTS)
      {
        string keyPrivateDecimal = Crypto.GenerateKeyPrivate();

        if (indexesCovered.Add(DatabaseAccounts.GetIndexSegment(Crypto.GetHash160KeyPublic(keyPrivateDecimal))))
          keysNew.Add(keyPrivateDecimal);
      }

      return keysNew;
    }

    Dictionary<byte[], long> LoadBalancesRevenue()
    {
      if (BalancesRevenue == null && Blockchain.Synchronizer.IsAccountsAtTip())
        BalancesRevenue = Wallet.GetHash160sKey()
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
        ["revenue"] = balancesRevenue?.Values.Sum(),
        ["blockReward"] = GetBlockReward(Blockchain.GetHeight() + 1),
        ["accountsRevenue"] = balancesRevenue?.Select(balance => new Dictionary<string, object>
        {
          ["address"] = balance.Key.BinaryToBase58Check(),
          ["balance"] = balance.Value,
          ["credits"] = creditsUnspent
            .Where(c => c[NAME_FIELD_ID_ACCOUNT].AsBinary.IsAllBytesEqual(balance.Key))
            .Select(c => new Dictionary<string, object>
            {
              ["hashTX"] = c[NAME_FIELD_HASH_TX].AsBinary.ToHexString(),
              ["index"] = c[NAME_FIELD_INDEX].AsInt32,
              ["hashBlock"] = c[NAME_FIELD_HASH_BLOCK].AsBinary.ToHexString(),
              ["value"] = c[NAME_FIELD_VALUE].AsInt64
            })
            .ToList()
        }).ToList(),
        ["levelWithdrawalAuto"] = LevelWithdrawalAuto,
        ["canisterBlocksMinedAwaitingAnchor"] = CanisterBlocksMinedAwaitingAnchor.FindAll()
          .OrderBy(documentBlock => documentBlock[NAME_FIELD_HEIGHT].AsInt32)
          .Select(documentBlock => Blockchain.ParseHeaderAwaitingAnchor(documentBlock).GetSnapshotState())
          .ToList()
      };
    }

    internal void PruneCanisterBlocksMinedAwaitingAnchor(int heightParent)
    {
      BsonExpression queryPruned = Query.LTE(NAME_FIELD_LOCK_TIME_ANCHOR, heightParent - BITCOIN_REORG_MARGIN);

      AnchorerParent.DeleteAnchorsUnsent(CanisterBlocksMinedAwaitingAnchor.Find(queryPruned).Select(d => d[NAME_FIELD_ID].AsBinary).ToList());
      CanisterBlocksMinedAwaitingAnchor.DeleteMany(queryPruned);
    }

    internal List<TXBToken> WithdrawRevenue(byte[] iDAccountTarget, long fee)
    {
      if (!Blockchain.Synchronizer.IsAccountsAtTip())
        throw new ProtocolException("The revenue is unknown while the accounts synchronize.");

      List<TXBToken> tXs = [];

      foreach (byte[] hash160 in Wallet.GetHash160sKey())
      {
        long balance = (long)Blockchain.GetBalanceAccount(hash160);

        if (balance <= fee)
          continue;

        TXBToken tX = Blockchain.CreateTXBTokenUnsigned(Wallet.GetKeyPublic(hash160), fee, [new TXOutputP2PKH(balance - fee, iDAccountTarget)]);
        tX.Serialize(Wallet, Blockchain.IDToken);

        NetworkBToken.SendTX(tX.TXRaw);

        tXs.Add(tX);
      }

      if (tXs.Count == 0)
        throw new ProtocolException($"No revenue account holds more than the fee {fee}.", "fee");

      return tXs;
    }

    internal void StartMining(long budget)
    {
      if (budget <= 0)
        throw new ProtocolException($"Budget {budget} must be above zero.", "budget");

      Budget = budget;

      SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_BUDGET,
        ["budget"] = budget
      });

      FeeAnchor = AnchorerParent.GetFeeAnchorMin();

      if (TimerMining != null)
        return;

      TimerMining = new Timer(
        _ => Blockchain.RunLocked(() => RunTimer(() => MineBlock(0))),
        null,
        0,
        Timeout.Infinite);
    }

    internal void StopMining()
    {
      TimerMining?.Dispose();
      TimerMining = null;
    }

    internal bool IsMining()
    {
      return TimerMining != null;
    }

    internal void SetWithdrawalAuto(byte[] iDAccountTarget, long fee, long level)
    {
      if (level <= 0)
        throw new ProtocolException($"Level {level} must be above zero.", "level");

      if (fee < 0)
        throw new ProtocolException($"Fee {fee} must not be negative.", "fee");

      IDAccountWithdrawalAuto = iDAccountTarget;
      FeeWithdrawalAuto = fee;
      LevelWithdrawalAuto = level;

      SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_WITHDRAWAL_AUTO,
        ["address"] = iDAccountTarget.BinaryToBase58Check(),
        ["fee"] = fee,
        ["level"] = level
      });
    }

    internal void StopWithdrawalAuto()
    {
      LevelWithdrawalAuto = null;
      SettingsStored.Delete(ID_WITHDRAWAL_AUTO);
    }

    void TryWithdrawAuto()
    {
      if (LevelWithdrawalAuto is not long level
        || !Blockchain.Synchronizer.IsAccountsAtTip()
        || Wallet.GetHash160sKey().Sum(hash160 => (long)Blockchain.GetBalanceAccount(hash160)) < level)
        return;

      try
      {
        WithdrawRevenue(IDAccountWithdrawalAuto, FeeWithdrawalAuto);
      }
      catch
      {
      }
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

      if (countAnchorsMissed > 0)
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
      catch
      {
        StopMining();
        return;
      }

      double millisecondsDelayMean = (double)AnchorerParent.GetCostAnchor(FeeAnchor) * SECONDS_PERIOD_BUDGET * 1000 / Budget;
      double millisecondsDelay = -millisecondsDelayMean * Math.Log(1 - Random.Shared.NextDouble());

      TimerMining?.Change((long)Math.Min(millisecondsDelay, uint.MaxValue - 1), Timeout.Infinite);
    }

    internal void MineBlock(int countAnchorsMissed)
    {
      if (!BlockchainParent.IsBlockTipAtHeaderTip()
        || !NetworkParent.IsPeerConnected()
        || !Blockchain.Synchronizer.IsAccountsAtTip()
        || (Wallet.FindHash160Key(Blockchain.TXPool.IsAccountExistingNext) ?? Wallet.FindHash160Key(Blockchain.TXPool.CanReceive)) is not byte[] iDAccountCoinbase)
        return;

      Block block;

      try
      {
        block = Blockchain.CreateBlockNext(iDAccountCoinbase);
      }
      catch (ProtocolException)
      {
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
        return;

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
      BsonDocument documentBlock = CreateDocumentBlockAwaitingAnchor(block);
      documentBlock[NAME_FIELD_LOCK_TIME_ANCHOR] = BlockchainParent.GetHeight();
      CanisterBlocksMinedAwaitingAnchor.Upsert(documentBlock);

      return true;
    }
  }
}
