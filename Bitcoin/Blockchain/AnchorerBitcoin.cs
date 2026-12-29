namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class AnchorerBitcoin : Anchorer
  {
    const double FEE_PER_BYTE_RAISE_ANCHOR = 1;
    const double FEE_PER_BYTE_DECREASE_ANCHOR = 0.1;

    const int LENGTH_ANCHOR = LENGTH_TX_OVERHEAD
      + LENGTH_P2PKH_INPUT
      + LENGTH_OUTPUT_OVERHEAD
      + TXOutputTokenAnchor.LENGTH_SCRIPT_ANCHOR_TOKEN
      + LENGTH_P2PKH_OUTPUT;

    const long FEE_SURCHARGE_REPLACEMENT_ANCHOR = FEE_PER_BYTE_INCREMENTAL_RELAY * LENGTH_ANCHOR;

    NetworkBitcoin Network;
    internal WalletBitcoin Wallet;


    internal AnchorerBitcoin(BlockchainBitcoin blockchain, NetworkBitcoin network, WalletBitcoin wallet)
      : base(blockchain)
    {
      Network = network;
      network.Anchorer = this;
      Wallet = wallet;
      wallet.SendersTX.Add(this);
    }

    protected override void RollBackBlock(Block block)
    {
      foreach (TXBitcoin anchor in LoadTXsUnconfirmed().Cast<TXBitcoin>())
        if (anchor.Inputs.Any(i => block.TXsWallet.Any(t => t.Hash.IsAllBytesEqual(i.TXIDOutput))))
          DeleteTX(anchor);

      base.RollBackBlock(block);
    }

    protected override bool IsAnchorMissed(TX anchor)
    {
      return anchor.LockTime < Blockchain.GetHeight();
    }

    protected override bool IsAnchorOwn(TX anchor)
    {
      return ((TXBitcoin)anchor).GetIDsAccountInput().All(WalletMining.IsKeyOwned);
    }

    protected override bool IsAnchorQueued(TX anchor)
    {
      return Network.IsTXQueued(anchor.Hash);
    }

    protected override bool TryRemoveTXQueued(TX tX)
    {
      return Network.TryRemoveTXQueued(tX.Hash);
    }

    internal List<TX> LoadAnchorsPending()
    {
      return LoadTXsUnconfirmed().Where(a => !IsAnchorMissed(a)).ToList();
    }

    long GetFunds(HashSet<byte[]> iDsAccount)
    {
      return Wallet.LoadOutputsFree(iDsAccount.Contains, this).Sum(o => o.Value)
        - LoadTXsUnconfirmed().Where(t => ((TXBitcoin)t).GetIDsAccountInput().All(iDsAccount.Contains)).Sum(t => t.Fee);
    }

    internal override long GetFeeAnchorMin()
    {
      return FEE_SURCHARGE_REPLACEMENT_ANCHOR;
    }

    internal override long GetStepFeeRaise()
    {
      return (long)(FEE_PER_BYTE_RAISE_ANCHOR * LENGTH_ANCHOR);
    }

    internal override long GetStepFeeDecrease()
    {
      return Math.Max(1, (long)(FEE_PER_BYTE_DECREASE_ANCHOR * LENGTH_ANCHOR));
    }

    (TXBitcoin anchorReplaced, List<WalletBitcoin.TXOutputOwned> outputsReplaced) FindAnchorReplaced(List<TXBitcoin> anchorsUnconfirmed, HashSet<byte[]> hashesAnchorUnsent, TXOutputTokenAnchor tokenAnchor, int heightTip, long feeAnchor)
    {
      bool IsUnsentBelowFee(TXBitcoin anchor)
      {
        return hashesAnchorUnsent.Contains(anchor.Hash)
          && anchor.Fee < GetFeeAnchor(feeAnchor, null, anchor.Inputs.Count, anchor.TXOutputs.Count - 1);
      }

      foreach (TXBitcoin anchor in anchorsUnconfirmed
        .Where(t => IsUnsentBelowFee(t)
          || t.LockTime != heightTip
          || !t.TXOutputs.OfType<TXOutputTokenAnchor>().Single().HashBlockPreviousReferenced.IsAllBytesEqual(tokenAnchor.HashBlockPreviousReferenced))
        .OrderByDescending(IsUnsentBelowFee)
        .ThenByDescending(t => t.LockTime == heightTip))
      {
        List<WalletBitcoin.TXOutputOwned> outputsAnchor = Wallet.LoadOutputsSpent(anchor);

        if (!outputsAnchor.Contains(null))
          return (anchor, outputsAnchor);
      }

      return (null, []);
    }

    static int GetLengthAnchor(int countInputs, int countOutputsChange)
    {
      return LENGTH_TX_OVERHEAD
        + countInputs * LENGTH_P2PKH_INPUT
        + LENGTH_OUTPUT_OVERHEAD
        + TXOutputTokenAnchor.LENGTH_SCRIPT_ANCHOR_TOKEN
        + countOutputsChange * LENGTH_P2PKH_OUTPUT;
    }

    static long GetFeeAnchor(long feeAnchor, TXBitcoin anchorReplaced, int countInputs, int countOutputsChange)
    {
      int lengthAnchor = GetLengthAnchor(countInputs, countOutputsChange);

      if (anchorReplaced == null)
        return feeAnchor * lengthAnchor / LENGTH_ANCHOR;

      long feePerLengthAnchor = Math.Max(
        feeAnchor,
        anchorReplaced.Fee * LENGTH_ANCHOR / GetLengthAnchor(anchorReplaced.Inputs.Count, anchorReplaced.TXOutputs.Count - 1) + FEE_SURCHARGE_REPLACEMENT_ANCHOR);

      return Math.Max(
        feePerLengthAnchor * lengthAnchor / LENGTH_ANCHOR,
        anchorReplaced.Fee + FEE_PER_BYTE_INCREMENTAL_RELAY * lengthAnchor);
    }

    void AddOutputsChange(TXBitcoin tXAnchor, List<WalletBitcoin.TXOutputOwned> outputsSpent, long valueChangeMin, int countOutputsSmall, long valueOutputSmall, Func<int, long> getFee)
    {
      for (int i = 0; i < countOutputsSmall; i++)
        tXAnchor.TXOutputs.Add(new TXOutputP2PKH(valueOutputSmall, outputsSpent[0].IDAccount));

      long valueChange = outputsSpent.Sum(o => o.Value) - countOutputsSmall * valueOutputSmall - getFee(countOutputsSmall + 1);

      if (valueChange >= valueChangeMin)
        tXAnchor.TXOutputs.Add(new TXOutputP2PKH(valueChange, outputsSpent[0].IDAccount));
    }

    internal override long GetCostAnchor(long feeAnchor)
    {
      return Math.Max(VALUE_DUST_P2PKH, GetFeeAnchor(feeAnchor, null, 1, 0));
    }

    internal override bool TryCreateTXAnchor(TXOutputTokenAnchor tokenAnchor, long feeAnchor, long budget)
    {
      int heightTip = Blockchain.GetHeight();

      List<TXBitcoin> anchorsUnconfirmed = LoadTXsUnconfirmed().Where(IsAnchorOwn).Cast<TXBitcoin>().ToList();

      HashSet<byte[]> hashesAnchorUnsent = new(LoadAnchorsUnsent().Select(a => a.Hash), new EqualityComparerByteArray());

      (TXBitcoin anchorReplaced, List<WalletBitcoin.TXOutputOwned> outputsSpent) = FindAnchorReplaced(anchorsUnconfirmed, hashesAnchorUnsent, tokenAnchor, heightTip, feeAnchor);

      TXBitcoin anchorHeldByPeers = anchorReplaced != null && !Network.TryRemoveTXQueued(anchorReplaced.Hash) ? anchorReplaced : null;

      List<WalletBitcoin.TXOutputOwned> outputsFree = Wallet.LoadOutputsFree(WalletMining.IsKeyOwned);

      long valueChangeMin = Math.Max(VALUE_DUST_P2PKH, feeAnchor * LENGTH_P2PKH_INPUT / LENGTH_ANCHOR);
      long valueSpent = outputsSpent.Sum(o => o.Value);

      long valueOutputSmall = GetCostAnchor(feeAnchor);
      WalletBitcoin.TXOutputOwned outputReserve = outputsFree.MaxBy(o => o.Value);
      int countOutputsSmallMissing = Math.Max(0, (int)(3 * budget / valueOutputSmall) - (outputsFree.Count - (outputReserve == null ? 0 : 1)));

      List<WalletBitcoin.TXOutputOwned> outputsCandidate = outputsFree.OrderBy(o => o.Value).ToList();

      if (anchorReplaced == null && countOutputsSmallMissing > 0 && outputReserve != null)
      {
        outputsCandidate.Remove(outputReserve);
        outputsSpent.Add(outputReserve);
        valueSpent += outputReserve.Value;
      }

      while (valueSpent < GetFeeAnchor(feeAnchor, anchorHeldByPeers, outputsSpent.Count, 0))
      {
        if (outputsCandidate.Count == 0 || outputsSpent.Count == COUNT_INPUTS_MAX)
        {
          if (anchorReplaced != null && feeAnchor > GetFeeAnchorMin())
          {
            feeAnchor = GetFeeAnchorMin();
            continue;
          }

          if (anchorReplaced != null)
            Network.SendTX(anchorReplaced);

          return false;
        }

        WalletBitcoin.TXOutputOwned outputAdded = outputsCandidate.FirstOrDefault(o => valueSpent + o.Value >= GetFeeAnchor(feeAnchor, anchorHeldByPeers, outputsSpent.Count + 1, 0))
          ?? outputsCandidate[0];

        outputsCandidate.Remove(outputAdded);
        outputsSpent.Add(outputAdded);
        valueSpent += outputAdded.Value;
      }

      TXBitcoin tXAnchor = Wallet.CreateTX(outputsSpent, heightTip);

      tokenAnchor.Serialize();
      tXAnchor.TXOutputs.Add(tokenAnchor);

      int countOutputsSmall = 0;

      while (countOutputsSmall < countOutputsSmallMissing
        && valueSpent - (countOutputsSmall + 1) * valueOutputSmall - GetFeeAnchor(feeAnchor, anchorHeldByPeers, outputsSpent.Count, countOutputsSmall + 2) >= valueChangeMin)
        countOutputsSmall++;

      AddOutputsChange(
        tXAnchor,
        outputsSpent,
        valueChangeMin,
        countOutputsSmall,
        valueOutputSmall,
        countOutputsChange => GetFeeAnchor(feeAnchor, anchorHeldByPeers, outputsSpent.Count, countOutputsChange));

      Wallet.SerializeTX(tXAnchor, outputsSpent, WalletMining);
      Network.SendTX(tXAnchor);

      if (anchorReplaced != null)
        TXsStored.Delete(anchorReplaced.Hash);

      TXsStored.Insert(CreateDocumentTXStored(tXAnchor));

      Blockchain.AnnounceTransition(
        anchorReplaced == null ? KIND_ANCHOR_CREATED : KIND_ANCHOR_REPLACED,
        anchorReplaced == null ? [tXAnchor.Hash] : [anchorReplaced.Hash, tXAnchor.Hash]);

      Console.WriteLine(
        $"Anchor TX {tXAnchor.Hash.ToHexString()} with fee {tXAnchor.Fee} referencing BToken block {tokenAnchor.HashBlockReferenced.ToHexString()} spends {string.Join(", ", outputsSpent.Select(o => $"output {o.Index} of {o.TXID.ToHexString()}"))}" +
        (anchorReplaced != null ? $" and replaces anchor TX {anchorReplaced.Hash.ToHexString()}." : "."));

      return true;
    }
  }
}
