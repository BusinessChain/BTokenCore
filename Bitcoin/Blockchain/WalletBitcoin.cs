using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal class WalletBitcoin
  {
    internal const string NAME_COLLECTION_RESYNC_REQUESTED = "resyncRequested";

    BlockchainBitcoin Blockchain;

    ILiteCollection<BsonDocument> IDsAccountTrackedStored;
    HashSet<byte[]> IDsAccountTracked;
    internal Dictionary<byte[], TXOutputOwned> OutputsOwned = new(new EqualityComparerByteArray());
    internal List<SenderTX> SendersTX = new();
    int HeightSpentDeleted;


    internal WalletBitcoin(BlockchainBitcoin blockchain)
    {
      Blockchain = blockchain;

      IDsAccountTrackedStored = blockchain.LiteDatabase.GetCollection<BsonDocument>("iDsAccountTracked");
      IDsAccountTracked = new(IDsAccountTrackedStored.FindAll().Select(d => d[NAME_FIELD_ID].AsBinary), new EqualityComparerByteArray());

      blockchain.OnBlockLoaded += ReplayBlockCompact;
      blockchain.OnBlockInsertedInTransaction += InsertBlock;
      blockchain.OnBlockRolledBackInTransaction += RollBackBlock;
    }

    internal void TrackAccounts(List<byte[]> iDsAccount, bool isResync)
    {
      Blockchain.LiteDatabase.RunTransaction(() =>
      {
        IDsAccountTrackedStored.Upsert(iDsAccount.Select(id => new BsonDocument { [NAME_FIELD_ID] = id }));

        if (isResync)
          Blockchain.LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_RESYNC_REQUESTED).Upsert(new BsonDocument { [NAME_FIELD_ID] = 0 });
      });

      IDsAccountTracked.UnionWith(iDsAccount);
    }

    internal bool IsResyncRequested()
    {
      return Blockchain.LiteDatabase.CollectionExists(NAME_COLLECTION_RESYNC_REQUESTED);
    }

    internal void CheckSynchronized()
    {
      if (!Blockchain.IsBlockTipAtHeaderTip())
        throw new ProtocolException("The Bitcoin chain still synchronizes, so the free funds are not known yet.");
    }

    internal bool IsAccountTracked(byte[] iDAccount)
    {
      return IDsAccountTracked.Contains(iDAccount);
    }

    void InsertBlock(Block block)
    {
      int height = block.Header.Height;

      foreach (TXBitcoin tX in block.TXs)
      {
        bool isTXWallet = false;

        foreach (TXInputBitcoin tXInput in tX.Inputs)
          if (OutputsOwned.TryGetValue(TXOutputOwned.CreateID(tXInput.TXIDOutput, tXInput.IndexOutput), out TXOutputOwned outputSpent))
          {
            outputSpent.HeightSpent = height;
            isTXWallet = true;
          }

        for (int i = 0; i < tX.TXOutputs.Count; i++)
          if (tX.TXOutputs[i] is TXOutputP2PKH tXOutput && IsAccountTracked(tXOutput.IDAccount))
          {
            byte[] iD = TXOutputOwned.CreateID(tX.Hash, i);

            OutputsOwned[iD] = new TXOutputOwned
            {
              ID = iD,
              TXID = tX.Hash,
              Index = i,
              IDAccount = tXOutput.IDAccount,
              Value = tXOutput.Value,
              HeightCreated = height,
              HashBlockCreated = block.Header.Hash
            };
            isTXWallet = true;
          }

        if (isTXWallet)
        {
          tX.TXRaw ??= block.Buffer[tX.IndexBuffer..(tX.IndexBuffer + tX.CountBytes)];
          block.TXsWallet.Add(tX);
        }
      }

      foreach (TXOutputOwned output in OutputsOwned.Values)
        if (output.HeightSpent > 0 && output.HeightSpent <= height - BITCOIN_REORG_MARGIN)
          OutputsOwned.Remove(output.ID);

      HeightSpentDeleted = Math.Max(HeightSpentDeleted, height - BITCOIN_REORG_MARGIN);
    }

    void RebuildFunds(int heightMax)
    {
      OutputsOwned.Clear();
      HeightSpentDeleted = 0;

      foreach (Block blockCompact in Blockchain.LoadBlocksCompactMainChain().TakeWhile(b => b.Header.Height <= heightMax))
        ReplayBlockCompact(blockCompact);
    }

    void ReplayBlockCompact(Block blockCompact)
    {
      InsertBlock(new Block(0)
      {
        Header = blockCompact.Header,
        TXs = blockCompact.TXsWallet
      });
    }

    void RollBackBlock(Block block)
    {
      int height = block.Header.Height;

      if (height <= HeightSpentDeleted)
      {
        RebuildFunds(height - 1);
        return;
      }

      foreach (TXOutputOwned output in OutputsOwned.Values)
        if (output.HeightCreated == height)
          OutputsOwned.Remove(output.ID);
        else if (output.HeightSpent == height)
          output.HeightSpent = 0;
    }

    internal List<TXOutputOwned> LoadOutputsFree(Func<byte[], bool> isAccountSelected, SenderTX senderIgnored = null)
    {
      HashSet<byte[]> iDsOutputOccupied = new(
        SendersTX
          .Where(s => s != senderIgnored)
          .SelectMany(s => s.LoadTXsUnconfirmed())
          .SelectMany(t => ((TXBitcoin)t).Inputs)
          .Select(i => TXOutputOwned.CreateID(i.TXIDOutput, i.IndexOutput)),
        new EqualityComparerByteArray());

      return OutputsOwned.Values
        .Where(o => o.HeightSpent == 0 && isAccountSelected(o.IDAccount) && !iDsOutputOccupied.Contains(o.ID))
        .ToList();
    }

    internal List<TXOutputOwned> LoadOutputsSpent(TXBitcoin tX)
    {
      return tX.Inputs
        .Select(i => OutputsOwned.GetValueOrDefault(TXOutputOwned.CreateID(i.TXIDOutput, i.IndexOutput)))
        .ToList();
    }

    internal TXBitcoin CreateTX(List<TXOutputOwned> outputsSpent, int lockTime)
    {
      TXBitcoin tX = new()
      {
        LockTime = lockTime
      };

      foreach (TXOutputOwned outputSpent in outputsSpent)
        tX.Inputs.Add(new TXInputBitcoin
        {
          TXIDOutput = outputSpent.TXID,
          IndexOutput = outputSpent.Index
        });

      return tX;
    }

    internal void SerializeTX(TXBitcoin tX, List<TXOutputOwned> outputsSpent, Wallet wallet)
    {
      tX.Fee = outputsSpent.Sum(o => o.Value) - tX.GetValueOutputs();

      if (tX.Fee < 0)
        throw new ProtocolException($"The outputs of the transaction exceed its inputs by {-tX.Fee} satoshis.");

      tX.Serialize(wallet, outputsSpent.Select(o => o.IDAccount).ToList());
    }

    internal class TXOutputOwned
    {
      internal byte[] ID;
      internal byte[] TXID;
      internal int Index;
      internal byte[] IDAccount;
      internal long Value;
      internal int HeightCreated;
      internal int HeightSpent;
      internal byte[] HashBlockCreated;


      internal static byte[] CreateID(byte[] tXID, int index)
      {
        return [.. tXID, .. BitConverter.GetBytes(index)];
      }
    }
  }
}
