using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class Miner
  {
    string ReasonStop;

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
        }).ToList()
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
  }
}
