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
  }
}
