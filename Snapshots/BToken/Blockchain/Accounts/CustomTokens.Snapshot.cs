namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class CustomTokens
  {
    internal List<Dictionary<string, object>> GetSnapshotState()
    {
      return Entries.Where(e => ParseName(e.IDCustomToken) == null).Select(e => new Dictionary<string, object>
      {
        ["iDCustomToken"] = e.IDCustomToken.BinaryToBase58Check(),
        ["balance"] = e.Balance
      }).ToList();
    }
  }
}
