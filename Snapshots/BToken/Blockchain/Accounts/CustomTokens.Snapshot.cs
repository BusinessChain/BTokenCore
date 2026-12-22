namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class CustomTokens
  {
    internal List<Dictionary<string, object>> GetSnapshotState()
    {
      return Entries.Select(e => new Dictionary<string, object>
      {
        ["iDCustomToken"] = e.IDCustomToken.EncodeIDCustomToken(),
        ["balance"] = e.Balance
      }).ToList();
    }

    internal List<Dictionary<string, object>> GetSnapshotOffers()
    {
      return Offers.Select(o => CreateSnapshotOffer(o.IDCustomToken, o.IDAccount, o.Amount)).ToList();
    }

    internal static Dictionary<string, object> CreateSnapshotOffer(byte[] iDCustomToken, byte[] iDAccount, long amount)
    {
      return new Dictionary<string, object>
      {
        ["iDCustomToken"] = iDCustomToken.EncodeIDCustomToken(),
        ["address"] = iDAccount.BinaryToBase58Check(),
        ["amount"] = amount
      };
    }
  }
}
