namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleOutbound
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      return new Dictionary<string, object>
      {
        ["isPaying"] = WalletPaying != null,
        ["budget"] = Budget,
        ["address"] = IDAccountPaying?.BinaryToBase58Check(),
        ["reasonPaymentFailed"] = ReasonPaymentFailed,
        ["prices"] = PricesByIP.ToDictionary(p => p.Key, p => p.Value.price),
        ["providers"] = Network.ProvidersOutboundStored.FindAll().Select(p => new Dictionary<string, object>
        {
          ["address"] = p["_id"].AsBinary.BinaryToBase58Check(),
          ["ip"] = p[NAME_FIELD_IP].AsString,
          ["credit"] = p[NAME_FIELD_CREDIT].AsInt64,
          ["prepaid"] = p[NAME_FIELD_PREPAID].AsInt64,
          ["earned"] = p[NAME_FIELD_EARNED].AsInt64
        }).ToList()
      };
    }
  }
}
