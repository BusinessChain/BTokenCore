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
    Anchorer AnchorerParent;
    internal Wallet Wallet;

    const int SECONDS_PERIOD_BUDGET = 600;
    const int SECONDS_TEMPLATE_REFRESH = 30;

    Timer TimerMining;
    long Budget;
    uint NonceBlockNext;
    string StateMiner = "";
    string OutcomeAnchorsLast = "";
    int HeightTipParentRound = -1;
    byte[] HashTipRound;
    int CountAnchorsRound;
    long FeeAnchor;
    long? Revenue;

    const string ID_WITHDRAWAL_AUTO = "withdrawalAuto";
    const string ID_BUDGET = "budget";

    ILiteCollection<BsonDocument> SettingsStored;
    byte[] IDAccountWithdrawalAuto;
    long FeeWithdrawalAuto;
    long? LevelWithdrawalAuto;


    internal Miner(BlockchainBToken blockchain, NetworkBToken networkBToken, Blockchain blockchainParent, Network networkParent, Blockchain.Anchorer anchorer)
    {
      Blockchain = blockchain;
      NetworkBToken = networkBToken;
      BlockchainParent = blockchainParent;
      NetworkParent = networkParent;
      AnchorerParent = anchorer;
      Wallet = new Wallet(blockchain.NameToken);
      Wallet.AddKeys(CreateKeysCoveringSegments());
      NonceBlockNext = (uint)Random.Shared.Next();

      SettingsStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("settingsMiner");

      if (SettingsStored.FindById(ID_WITHDRAWAL_AUTO) is BsonDocument withdrawalAuto)
      {
        IDAccountWithdrawalAuto = withdrawalAuto["address"].AsString.Base58CheckToBinary();
        FeeWithdrawalAuto = withdrawalAuto["fee"].AsInt64;
        LevelWithdrawalAuto = withdrawalAuto["level"].AsInt64;
      }

      if (SettingsStored.FindById(ID_BUDGET) is BsonDocument budget)
        Budget = budget["budget"].AsInt64;

      blockchainParent.OnBlockInserted += HandleParentTip;
      blockchain.OnBlockInserted += block =>
      {
        Revenue = null;
        TryWithdrawAuto();
        ScheduleReanchor(block.Header.Hash);
      };
      blockchain.OnBlockRolledBack += block =>
      {
        Revenue = null;
        ScheduleReanchor(block.Header.HashPrevious);
      };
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

    long? GetRevenue()
    {
      return Revenue ??= Wallet.GetHash160sKey().Aggregate((long?)0, (sum, hash160) => sum + Blockchain.GetBalanceAccount(hash160));
    }

    internal Dictionary<string, object> GetSnapshotState()
    {
      return new Dictionary<string, object>
      {
        ["isMining"] = TimerMining != null,
        ["budget"] = Budget,
        ["feeAnchor"] = FeeAnchor,
        ["stateMiner"] = StateMiner,
        ["revenue"] = GetRevenue(),
        ["levelWithdrawalAuto"] = LevelWithdrawalAuto
      };
    }

    internal List<TXBToken> CreateTXsRevenue(byte[] iDAccountTarget, long fee)
    {
      Revenue = null;

      List<TXBToken> tXs = [];

      foreach (byte[] hash160 in Wallet.GetHash160sKey())
      {
        if (Blockchain.GetBalanceAccount(hash160) is not long balance || balance <= fee)
          continue;

        TXBToken tX = Blockchain.CreateTXBTokenUnsigned(Wallet.GetKeyPublic(hash160), fee, [new TXOutputP2PKH(balance - fee, iDAccountTarget)]);
        tX.Serialize(Wallet, Blockchain.IDToken);

        tXs.Add(tX);
      }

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
      if (LevelWithdrawalAuto is not long level || GetRevenue() is not long revenue || revenue < level)
        return;

      try
      {
        List<TXBToken> tXs = CreateTXsRevenue(IDAccountWithdrawalAuto, FeeWithdrawalAuto);

        tXs.ForEach(t => NetworkBToken.SendTX(t.TXRaw));

        ReportState($"Withdrew {tXs.Count} payments of {tXs.Sum(t => t.TXOutputs.OfType<TXOutputP2PKH>().Sum(o => o.Value))} in total automatically.");
      }
      catch (Exception exception)
      {
        ReportState($"Automatic withdrawal failed with {exception.GetType().Name}: {exception.Message}");
      }
    }

    void HandleParentTip(Block blockParent)
    {
      if (TimerMining == null || blockParent.Header.HeaderNext != null)
        return;

      int heightParentTip = blockParent.Header.Height;

      if (HeightTipParentRound == heightParentTip - 1)
        if (AnchorerParent.CountAnchorsMissed(DateTime.UtcNow.AddSeconds(-SECONDS_TEMPLATE_REFRESH)) > 0)
        {
          OutcomeAnchorsLast = ", after a missed anchor";
          FeeAnchor += AnchorerParent.GetStepFeeRaise();
        }
        else
        {
          OutcomeAnchorsLast = ", after the last anchors were mined";
          FeeAnchor = Math.Max(AnchorerParent.GetFeeAnchorMin(), FeeAnchor - AnchorerParent.GetStepFeeDecrease());
        }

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
      catch (Exception exception)
      {
        ReportState($"Mining stopped after {exception.GetType().Name}: {exception.Message}");
        StopMining();
        return;
      }

      double millisecondsDelayMean = (double)AnchorerParent.GetCostAnchor(FeeAnchor) * SECONDS_PERIOD_BUDGET * 1000 / Budget;
      double millisecondsDelay = -millisecondsDelayMean * Math.Log(1 - Random.Shared.NextDouble());

      TimerMining?.Change((long)Math.Min(millisecondsDelay, uint.MaxValue - 1), Timeout.Infinite);
    }

    void ReportState(string state)
    {
      StateMiner = state;
      Console.WriteLine(state);
    }

    internal void MineBlock(int countAnchorsMissed)
    {
      int height = Blockchain.GetHeight() + 1;
      string prefixSkip = $"Mining round at height {height} skipped: ";

      string nameTokenParent = BlockchainParent.NameToken;

      if (!BlockchainParent.IsBlockTipAtHeaderTip())
      {
        ReportState(prefixSkip + $"the {nameTokenParent} blocks are not at the {nameTokenParent} header tip.");
        return;
      }

      if (!NetworkParent.IsPeerConnected())
        return;

      if (!Blockchain.Synchronizer.IsAccountsAtTip())
      {
        ReportState(prefixSkip + "the accounts are not at the tip.");
        return;
      }

      if ((Wallet.FindHash160Key(Blockchain.TXPool.IsAccountExistingNext) ?? Wallet.FindHash160Key(Blockchain.TXPool.CanReceive)) is not byte[] iDAccountCoinbase)
      {
        ReportState(prefixSkip + "no key of the Miner's Wallet can receive the coinbase.");
        return;
      }

      Block block;

      try
      {
        block = Blockchain.CreateBlockNext(iDAccountCoinbase);
      }
      catch (ProtocolException exception)
      {
        ReportState(prefixSkip + exception.Message);
        return;
      }

      Header header = block.Header;

      int heightParent = BlockchainParent.GetHeight();

      if (heightParent != HeightTipParentRound)
        CountAnchorsRound = 0;

      bool isReanchor = CountAnchorsRound > 0 && !header.HashPrevious.IsAllBytesEqual(HashTipRound);
      int countAnchors = isReanchor ? CountAnchorsRound : Math.Max(1, countAnchorsMissed);

      int countAnchorsSent = 0;

      while (countAnchorsSent < countAnchors && TryAnchorBlock(block, FeeAnchor))
        countAnchorsSent++;

      if (countAnchorsSent == 0)
      {
        ReportState(prefixSkip + $"too few funds for the anchor fee {FeeAnchor}.");
        return;
      }

      HeightTipParentRound = heightParent;
      HashTipRound = header.HashPrevious;

      if (isReanchor)
      {
        ReportState($"{countAnchorsSent} of {countAnchors} anchors of {nameTokenParent} round {heightParent} moved to the new tip at height {height}, anchor fee {FeeAnchor}.");
        return;
      }

      CountAnchorsRound += countAnchorsSent;

      ReportState(countAnchorsMissed > 0
        ? $"{countAnchorsSent} of {countAnchorsMissed} missed anchors replaced by anchors of {nameTokenParent} round {heightParent} for height {height}, anchor fee {FeeAnchor}{OutcomeAnchorsLast}."
        : $"Anchor {CountAnchorsRound} of {nameTokenParent} round {heightParent} sent for height {height}, anchor fee {FeeAnchor}{OutcomeAnchorsLast}.");

      OutcomeAnchorsLast = "";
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
      Blockchain.StoreBlockAwaitingAnchor(block, BlockchainParent.GetHeight());

      return true;
    }
  }
}
