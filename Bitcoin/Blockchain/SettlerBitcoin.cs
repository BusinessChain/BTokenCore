using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class SettlerBitcoin : SenderTX
  {
    const string NAME_FIELD_ID_ATOMIC_SWAP = "iDAtomicSwap";
    const string NAME_FIELD_FEE_START = "feeStart";
    const string NAME_FIELD_FEE_MAX = "feeMax";
    const string NAME_FIELD_HEIGHT_DEADLINE = "heightDeadline";
    const string NAME_FIELD_REASON_CANCELLED = "reasonCancelled";
    const string NAME_FIELD_HEIGHT_FUNDS_MISSING = "heightFundsMissing";
    const string REASON_CANCELLED_EXPIRED = "expired";
    internal const string REASON_CANCELLED_DELETED = "deleted";
    internal const string REASON_CANCELLED_UNRESERVED = "unreserved";
    const int SEQUENCE_LOCK_ONE_BLOCK = 1;
    const int FACTOR_FEE_HIGH = 5;
    const int LENGTH_RESERVATION = LENGTH_TX_OVERHEAD
      + LENGTH_P2PKH_INPUT
      + LENGTH_OUTPUT_OVERHEAD
      + TXOutputSettlement.LENGTH_SCRIPT_RESERVATION
      + LENGTH_P2PKH_OUTPUT;

    NetworkBitcoin Network;
    WalletBitcoin Wallet;
    LiteDatabase LiteDatabase;
    BlockchainBToken BlockchainBToken;
    Wallet WalletPayments = new([]);


    internal SettlerBitcoin(BlockchainBitcoin blockchain, NetworkBitcoin network, WalletBitcoin wallet, BlockchainBToken blockchainBToken)
      : base(blockchain, "settlements", "Settlement", BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_LISTED_FINISHED)
    {
      Network = network;
      network.Settler = this;
      Wallet = wallet;
      wallet.SendersTX.Add(this);
      LiteDatabase = blockchain.LiteDatabase;
      BlockchainBToken = blockchainBToken;

      blockchain.OnBlockInserted += HandleBlockInserted;
      blockchainBToken.OnBlockInserted += HandleBlockInserted;
    }

    void HandleBlockInserted(Block block)
    {
      if (block.Header.HeaderNext == null)
        ReplacePayments();
    }

    protected override bool TryRemoveTXQueued(TX tX)
    {
      return Network.TryRemoveTXQueued(tX.Hash);
    }

    protected override void InsertBlock(Block block)
    {
      base.InsertBlock(block);

      TXsStored.DeleteMany(Query.And(
        Query.EQ(NAME_FIELD_FEE_MAX, BsonValue.Null),
        Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0),
        Query.LTE(NAME_FIELD_HEIGHT_SENT, block.Header.Height - BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES)));

      DeletePaymentsUnfunded(block.Header.Height);

      WalletPayments.RemoveKeysExcept(new(LoadPaymentsWaiting(block.Header.Height).SelectMany(p => p.payment.GetIDsAccountInput()), new EqualityComparerByteArray()));
    }

    List<(byte[] iDAtomicSwap, TXBitcoin payment)> LoadPaymentsWaiting(int height)
    {
      return TXsStored.Find(Query.Not(NAME_FIELD_FEE_MAX, BsonValue.Null))
        .Where(d => d[NAME_FIELD_HEIGHT_CONFIRMED].AsInt32 is int heightConfirmed
          && (heightConfirmed == 0 || heightConfirmed <= height && height - heightConfirmed + 1 < BITCOIN_REORG_MARGIN))
        .Select(d => (d[NAME_FIELD_ID_ATOMIC_SWAP].AsBinary, (TXBitcoin)ParseTXStored(d)))
        .ToList();
    }

    internal bool IsPaymentWaiting()
    {
      return LoadPaymentsWaiting(Blockchain.GetHeight()).Count > 0;
    }

    internal void ResumePayments(Wallet wallet)
    {
      WalletPayments.AddKeys(wallet, LoadPaymentsWaiting(Blockchain.GetHeight()).SelectMany(p => p.payment.GetIDsAccountInput()));

      ReplacePayments();
    }

    void DeletePaymentsUnfunded(int height)
    {
      foreach (BsonDocument documentPayment in LoadDocumentsPaymentUnconfirmed())
      {
        TXBitcoin payment = (TXBitcoin)ParseTXStored(documentPayment);
        bool isFundsMissingStored = documentPayment.ContainsKey(NAME_FIELD_HEIGHT_FUNDS_MISSING);

        if (!Wallet.LoadOutputsSpent(payment).Contains(null))
        {
          if (isFundsMissingStored)
          {
            documentPayment.Remove(NAME_FIELD_HEIGHT_FUNDS_MISSING);
            TXsStored.Update(documentPayment);
          }
        }
        else if (!isFundsMissingStored)
        {
          documentPayment[NAME_FIELD_HEIGHT_FUNDS_MISSING] = height;
          TXsStored.Update(documentPayment);
        }
        else if (height - documentPayment[NAME_FIELD_HEIGHT_FUNDS_MISSING].AsInt32 >= BITCOIN_REORG_MARGIN)
        {
          DeleteTX(payment);

          Console.WriteLine($"Settlement TX {payment.Hash.ToHexString()} deleted at {Blockchain.NameToken} height {height}, because its funds have been missing for {BITCOIN_REORG_MARGIN} blocks.");
        }
      }
    }

    protected override bool TryReplaceTXByVersion(BsonDocument documentTX, TX tX, TX tXConflicting)
    {
      if (documentTX[NAME_FIELD_FEE_MAX].IsNull
        || !tXConflicting.TXOutputs.OfType<TXOutputSettlement>().Any(s => s.IsPayment && s.IDAtomicSwap.IsAllBytesEqual(documentTX[NAME_FIELD_ID_ATOMIC_SWAP].AsBinary)))
        return false;

      tXConflicting.Fee = tX.Fee + tX.GetValueOutputs() - tXConflicting.GetValueOutputs();
      ReplaceTXStored(documentTX, tXConflicting);

      return true;
    }

    void ReplaceTXStored(BsonDocument documentTX, TX tX)
    {
      TXsStored.Delete(documentTX[NAME_FIELD_ID]);

      documentTX[NAME_FIELD_ID] = tX.Hash;
      documentTX[NAME_FIELD_TX_RAW] = tX.TXRaw;
      documentTX[NAME_FIELD_FEE] = tX.Fee;

      TXsStored.Insert(documentTX);
    }

    List<WalletBitcoin.TXOutputOwned> SelectOutputs(long value, Func<byte[], bool> isAccountSelected)
    {
      List<WalletBitcoin.TXOutputOwned> outputs = [];
      long valueSelected = 0;

      foreach (WalletBitcoin.TXOutputOwned output in Wallet.LoadOutputsFree(isAccountSelected)
        .OrderByDescending(o => o.Value)
        .Take(COUNT_INPUTS_MAX))
      {
        outputs.Add(output);
        valueSelected += output.Value;

        if (valueSelected >= value)
          break;
      }

      return outputs;
    }

    internal TXBitcoin CreateTXSettlement(byte[] iDAtomicSwap, byte[] iDAccountReceive, byte[] iDAccountPaid, long amountPaid, long feeMax, int heightDeadline, Wallet wallet)
    {
      bool isPayment = iDAccountPaid != null;
      string nameParameterFee = isPayment ? "feeMax" : "fee";
      List<WalletBitcoin.TXOutputOwned> outputsSpent = SelectOutputs(amountPaid + feeMax, id => wallet.IsKeyOwned(id) && (isPayment || id.IsAllBytesEqual(iDAccountReceive)));
      long valueSpent = outputsSpent.Sum(o => o.Value);

      if (outputsSpent.Count == 0 || valueSpent < amountPaid + feeMax)
        throw new ProtocolException($"The free funds of {valueSpent} satoshis{(isPayment ? "" : $" on the address {iDAccountReceive.BinaryToBase58Check()}")} do not cover the amount {amountPaid} plus the fee {feeMax}.", nameParameterFee);

      TXOutputSettlement tXOutputSettlement = new()
      {
        IDAtomicSwap = iDAtomicSwap,
        IDAccountReceive = iDAccountReceive,
        IsPayment = isPayment
      };

      tXOutputSettlement.Serialize();

      long fee = isPayment ? GetFeePaymentStart(outputsSpent.Count, feeMax, heightDeadline) : feeMax;

      TXBitcoin tXSettlement = CreateTXSettlement(
        outputsSpent,
        isPayment ? [new TXOutputP2PKH(amountPaid, iDAccountPaid), tXOutputSettlement] : [tXOutputSettlement],
        fee,
        wallet);

      BsonDocument documentSettlement = CreateDocumentTXStored(tXSettlement);
      documentSettlement[NAME_FIELD_ID_ATOMIC_SWAP] = iDAtomicSwap;

      if (isPayment)
      {
        documentSettlement[NAME_FIELD_FEE_START] = fee;
        documentSettlement[NAME_FIELD_FEE_MAX] = feeMax;
        documentSettlement[NAME_FIELD_HEIGHT_DEADLINE] = heightDeadline;
      }

      TXsStored.Insert(documentSettlement);

      if (!Network.TrySendTX(tXSettlement))
      {
        TXsStored.Delete(tXSettlement.Hash);
        throw new ProtocolException($"No connected Bitcoin peer accepts the transaction with the fee {fee}, so it was not sent.", nameParameterFee);
      }

      if (isPayment)
        WalletPayments.AddKeys(wallet, outputsSpent.Select(o => o.IDAccount));

      Console.WriteLine($"Settlement TX {tXSettlement.Hash.ToHexString()} with fee {tXSettlement.Fee} {(isPayment ? $"pays {amountPaid} to {iDAccountPaid.BinaryToBase58Check()} for" : "reserves")} atomic swap {iDAtomicSwap.ToHexString()}.");

      return tXSettlement;
    }

    TXBitcoin CreateTXSettlement(List<WalletBitcoin.TXOutputOwned> outputsSpent, List<TXOutput> tXOutputs, long fee, Wallet wallet)
    {
      TXBitcoin tXSettlement = Wallet.CreateTX(outputsSpent, 0);

      tXSettlement.TXOutputs.AddRange(tXOutputs);

      if (tXOutputs.OfType<TXOutputSettlement>().Any(s => s.IsPayment))
        tXSettlement.Inputs.ForEach(i => i.Sequence = SEQUENCE_LOCK_ONE_BLOCK);

      long valueChange = outputsSpent.Sum(o => o.Value) - tXSettlement.GetValueOutputs() - fee;

      if (valueChange >= VALUE_DUST_P2PKH)
        tXSettlement.TXOutputs.Add(new TXOutputP2PKH(valueChange, outputsSpent[0].IDAccount));

      Wallet.SerializeTX(tXSettlement, outputsSpent, wallet);

      return tXSettlement;
    }

    static int GetLengthPayment(int countInputs)
    {
      return LENGTH_TX_OVERHEAD
        + countInputs * LENGTH_P2PKH_INPUT
        + LENGTH_OUTPUT_OVERHEAD
        + TXOutputSettlement.LENGTH_SCRIPT_PAYMENT
        + 2 * LENGTH_P2PKH_OUTPUT;
    }

    long GetFeePaymentStart(int countInputs, long feeMax, int heightDeadline)
    {
      if (heightDeadline <= Blockchain.GetHeight() + 1)
        return feeMax;

      long feePerKilobyte = Network.GetFeeFilterMedian() ?? 1000 * FEE_PER_BYTE_INCREMENTAL_RELAY;

      return (long)Math.Min(feeMax, Math.Ceiling((decimal)feePerKilobyte * GetLengthPayment(countInputs) / 1000));
    }

    static long GetFeePaymentRaised(BsonDocument documentPayment, TXBitcoin payment, int heightTip)
    {
      int heightSent = documentPayment[NAME_FIELD_HEIGHT_SENT].AsInt32;
      int countRaises = documentPayment[NAME_FIELD_HEIGHT_DEADLINE].AsInt32 - 1 - heightSent;
      long feeStart = documentPayment[NAME_FIELD_FEE_START].AsInt64;
      long feeMax = documentPayment[NAME_FIELD_FEE_MAX].AsInt64;

      long fee = GetFeePaymentRaised(feeStart, feeMax, heightTip - heightSent, countRaises);

      return fee < payment.Fee + FEE_PER_BYTE_INCREMENTAL_RELAY * GetLengthPayment(payment.Inputs.Count) ? payment.Fee : fee;
    }

    static long GetFeePaymentRaised(long feeStart, long feeMax, int indexRaise, int countRaises)
    {
      return feeStart + (feeMax - feeStart) * indexRaise / Math.Max(1, countRaises);
    }

    internal (long? feeLow, long? feeHigh) GetLimitsFeePayment(long amountPaid, int heightDeadline, HashSet<byte[]> iDsAccount)
    {
      List<WalletBitcoin.TXOutputOwned> outputsSpent = SelectOutputs(amountPaid, iDsAccount.Contains);

      if (heightDeadline <= Blockchain.GetHeight() || outputsSpent.Sum(o => o.Value) < amountPaid)
        return (null, null);

      long? feeLow = GetFeePaymentLow(outputsSpent.Count, heightDeadline);
      long? feeHigh = GetFeeHigh(GetLengthPayment(outputsSpent.Count));

      return (feeLow, feeLow > feeHigh ? feeLow : feeHigh);
    }

    internal long? GetFeeReservationHigh()
    {
      return GetFeeHigh(LENGTH_RESERVATION);
    }

    long? GetFeeHigh(int length)
    {
      long feesMax = Blockchain.GetFeesLatest(BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES).Max();

      return feesMax > 0 ? FACTOR_FEE_HIGH * feesMax * length / SIZE_BLOCK_VIRTUAL_MAX : null;
    }

    long? GetFeePaymentLow(int countInputs, int heightDeadline)
    {
      int countBlocksLeft = heightDeadline - Blockchain.GetHeight();
      List<long> feesBlocks = Blockchain.GetFeesLatest(countBlocksLeft);

      if (feesBlocks.Count < countBlocksLeft)
        return null;

      long feeTooLow = 0;
      long feeLow = (feesBlocks.Max() * GetLengthPayment(countInputs) / SIZE_BLOCK_VIRTUAL_MAX + 1) * countBlocksLeft;

      if (!IsFeeMaxHighEnough(feeLow, countInputs, heightDeadline, feesBlocks))
        return null;

      while (feeLow - feeTooLow > 1)
      {
        long feeMax = (feeLow + feeTooLow) / 2;

        if (IsFeeMaxHighEnough(feeMax, countInputs, heightDeadline, feesBlocks))
          feeLow = feeMax;
        else
          feeTooLow = feeMax;
      }

      return feeLow;
    }

    bool IsFeeMaxHighEnough(long feeMax, int countInputs, int heightDeadline, List<long> feesBlocks)
    {
      long feeStart = GetFeePaymentStart(countInputs, feeMax, heightDeadline);

      return feesBlocks
        .Where((fees, i) => fees > 0
          && GetFeePaymentRaised(feeStart, feeMax, i, feesBlocks.Count - 1) * SIZE_BLOCK_VIRTUAL_MAX >= fees * GetLengthPayment(countInputs))
        .Any();
    }

    static bool IsCancellation(TX payment)
    {
      return !payment.TXOutputs.OfType<TXOutputSettlement>().Any();
    }

    List<BsonDocument> LoadDocumentsPaymentUnconfirmed()
    {
      return TXsStored.Find(Query.And(
        Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0),
        Query.Not(NAME_FIELD_FEE_MAX, BsonValue.Null))).ToList();
    }

    internal void ReplacePayments()
    {
      if (!Blockchain.IsBlockTipAtHeaderTip() || !Network.IsPeerConnected())
        return;

      int heightTip = Blockchain.GetHeight();

      foreach (BsonDocument documentPayment in LoadDocumentsPaymentUnconfirmed())
      {
        TXBitcoin payment = (TXBitcoin)ParseTXStored(documentPayment);

        if (IsCancellation(payment))
        {
          if (!Network.IsTXQueued(payment.Hash))
            Network.SendTX(payment);

          continue;
        }

        TXOutputSettlement tXOutputSettlement = payment.TXOutputs.OfType<TXOutputSettlement>().Single();

        if (BlockchainBToken.AtomicSwaps.GetHeightBitcoinDeadline(tXOutputSettlement.IDAtomicSwap, tXOutputSettlement.IDAccountReceive) is int heightDeadline)
        {
          documentPayment[NAME_FIELD_HEIGHT_DEADLINE] = heightDeadline;
          TXsStored.Update(documentPayment);
        }

        List<WalletBitcoin.TXOutputOwned> outputsSpent = Wallet.LoadOutputsSpent(payment);

        if (outputsSpent.Contains(null))
          continue;

        string reasonCancelled = heightTip >= documentPayment[NAME_FIELD_HEIGHT_DEADLINE].AsInt32
          ? REASON_CANCELLED_EXPIRED
          : BlockchainBToken.AtomicSwaps.GetReasonPaymentCancelled(tXOutputSettlement.IDAtomicSwap, tXOutputSettlement.IDAccountReceive);

        if (!payment.GetIDsAccountInput().All(WalletPayments.IsKeyOwned))
        {
          if (reasonCancelled == null)
            Network.TrySendTX(payment);

          continue;
        }

        TXBitcoin tXReplacement;

        if (reasonCancelled != null)
        {
          int lengthCancellation = LENGTH_TX_OVERHEAD + outputsSpent.Count * LENGTH_P2PKH_INPUT + LENGTH_P2PKH_OUTPUT;

          tXReplacement = CreateTXSettlement(outputsSpent, [], payment.Fee + FEE_PER_BYTE_INCREMENTAL_RELAY * lengthCancellation, WalletPayments);

          if (tXReplacement.TXOutputs.Count == 0)
            continue;

          documentPayment[NAME_FIELD_REASON_CANCELLED] = reasonCancelled;
        }
        else
        {
          long fee = GetFeePaymentRaised(documentPayment, payment, heightTip);

          if (fee == payment.Fee)
          {
            Network.TrySendTX(payment);
            continue;
          }

          TXOutputP2PKH outputPaid = payment.TXOutputs.OfType<TXOutputP2PKH>().First();
          tXOutputSettlement.Serialize();

          tXReplacement = CreateTXSettlement(outputsSpent, [new TXOutputP2PKH(outputPaid.Value, outputPaid.IDAccount), tXOutputSettlement], fee, WalletPayments);

          if (!Network.TrySendTX(tXReplacement))
            continue;
        }

        LiteDatabase.RunTransaction(() => ReplaceTXStored(documentPayment, tXReplacement));

        bool isCancellation = IsCancellation(tXReplacement);

        if (isCancellation)
          Network.SendTX(tXReplacement);

        Console.WriteLine($"Settlement TX {tXReplacement.Hash.ToHexString()} with fee {tXReplacement.Fee} {(isCancellation ? $"cancels, reason {reasonCancelled}," : "replaces")} payment TX {payment.Hash.ToHexString()} with fee {payment.Fee}.");
      }
    }

    internal HashSet<byte[]> LoadIDsAtomicSwap()
    {
      return new(TXsStored.FindAll().Select(d => d[NAME_FIELD_ID_ATOMIC_SWAP].AsBinary), new EqualityComparerByteArray());
    }

    internal string GetReasonPaymentCancelled(byte[] iDAtomicSwap)
    {
      return TXsStored.Find(Query.EQ(NAME_FIELD_ID_ATOMIC_SWAP, iDAtomicSwap))
        .MaxBy(d => d[NAME_FIELD_HEIGHT_SENT].AsInt32) is BsonDocument documentSettlement
        && IsCancellation(ParseTXStored(documentSettlement))
          ? documentSettlement[NAME_FIELD_REASON_CANCELLED].AsString
          : null;
    }

    internal (long fee, long? feeNext, long feeMax)? GetFeesPayment(byte[] iDAtomicSwap)
    {
      foreach (BsonDocument documentPayment in LoadDocumentsPaymentUnconfirmed().Where(d => d[NAME_FIELD_ID_ATOMIC_SWAP].AsBinary.IsAllBytesEqual(iDAtomicSwap)))
      {
        TXBitcoin payment = (TXBitcoin)ParseTXStored(documentPayment);

        if (IsCancellation(payment))
          continue;

        int heightNext = Blockchain.GetHeight() + 1;

        return (
          payment.Fee,
          heightNext < documentPayment[NAME_FIELD_HEIGHT_DEADLINE].AsInt32 ? GetFeePaymentRaised(documentPayment, payment, heightNext) : null,
          documentPayment[NAME_FIELD_FEE_MAX].AsInt64);
      }

      return null;
    }

    internal bool IsPaymentSent(byte[] iDAtomicSwap)
    {
      return LoadTXsUnconfirmed()
        .SelectMany(t => t.TXOutputs.OfType<TXOutputSettlement>())
        .Any(s => s.IsPayment && s.IDAtomicSwap.IsAllBytesEqual(iDAtomicSwap));
    }
  }
}
