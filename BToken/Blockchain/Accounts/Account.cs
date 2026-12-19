using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class Account
  {
    internal const int LENGTH_ACCOUNT = 37;

    [BsonId]
    internal byte[] ID;

    [BsonField]
    internal int HeightAccountCreated;

    [BsonField]
    internal int Nonce;

    [BsonField]
    internal long Balance;

    [BsonField]
    internal CustomTokens CustomTokens = new();

    [BsonField]
    internal string Name;


    internal Account() { }

    internal void SpendTX(TXBToken tX, bool isTransferYielding, bool isNameYielding)
    {
      if (Balance == 0)
        throw new ProtocolException($"Staged account {this} referenced by TX {tX} is spent to zero and no longer exists.");

      if (HeightAccountCreated != tX.HeightAccountCreated || Nonce != tX.Nonce)
        throw new ProtocolException($"Staged account {this} referenced by TX {tX} has unequal nonce or heightAccountCreated.");

      long valueSpent = tX.GetValueOutputs() + tX.Fee;

      if (Balance < valueSpent)
        throw new ProtocolException($"Staged account {this} referenced by TX {tX} does not have enough fund.");

      if (CustomTokens.VerifyTX(tX, isTransferYielding, isNameYielding) > 0 && Balance == valueSpent)
        throw new ProtocolException($"TX {tX} spends the last BToken of staged account {this}, which still accepts custom tokens.");

      Nonce += 1;
      Balance -= valueSpent;
      CustomTokens.ApplyTX(tX, isTransferYielding, isNameYielding);
    }

    internal int GetLength()
    {
      return LENGTH_ACCOUNT + CustomTokens.GetLength();
    }

    internal int GetCountEntries()
    {
      return 1 + CustomTokens.GetCount();
    }
  }
}