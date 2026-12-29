using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal class WithdrawerBitcoin : SenderTX
  {
    const int COUNT_BLOCKS_UNCONFIRMED_MAX = 2016;

    NetworkBitcoin Network;
    WalletBitcoin Wallet;


    internal WithdrawerBitcoin(BlockchainBitcoin blockchain, NetworkBitcoin network, WalletBitcoin wallet)
      : base(blockchain, "withdrawals", "Withdrawal", BITCOIN_REORG_MARGIN)
    {
      Network = network;
      Wallet = wallet;
      wallet.SendersTX.Add(this);

      LoadTXsUnconfirmed().ForEach(network.SendTX);
    }

    protected override bool TryRemoveTXQueued(TX tX)
    {
      return Network.TryRemoveTXQueued(tX.Hash);
    }

    protected override void InsertBlock(Block block)
    {
      base.InsertBlock(block);

      foreach (BsonDocument documentWithdrawal in TXsStored.Find(Query.And(
        Query.EQ(NAME_FIELD_HEIGHT_CONFIRMED, 0),
        Query.LTE(NAME_FIELD_HEIGHT_SENT, block.Header.Height - COUNT_BLOCKS_UNCONFIRMED_MAX))).ToList())
        DeleteTX(ParseTXStored(documentWithdrawal));
    }

    internal TXBitcoin CreateTXWithdrawal(byte[] iDAccountTarget, long fee, Wallet wallet)
    {
      List<WalletBitcoin.TXOutputOwned> outputsSpent = Wallet.LoadOutputsFree(wallet.IsKeyOwned).OrderByDescending(o => o.Value).Take(COUNT_INPUTS_MAX).ToList();

      long value = outputsSpent.Sum(o => o.Value) - fee;

      if (value < VALUE_DUST_P2PKH)
        throw new ProtocolException($"The free funds minus the fee {fee} do not reach the dust limit of {VALUE_DUST_P2PKH} satoshis.", "fee");

      TXBitcoin tXWithdrawal = Wallet.CreateTX(outputsSpent, 0);

      tXWithdrawal.TXOutputs.Add(new TXOutputP2PKH(value, iDAccountTarget));

      Wallet.SerializeTX(tXWithdrawal, outputsSpent, wallet);
      TXsStored.Insert(CreateDocumentTXStored(tXWithdrawal));
      Network.SendTX(tXWithdrawal);

      Console.WriteLine($"Withdrawal TX {tXWithdrawal.Hash.ToHexString()} with fee {tXWithdrawal.Fee} sends {value} to {iDAccountTarget.BinaryToBase58Check()}.");

      return tXWithdrawal;
    }
  }
}
