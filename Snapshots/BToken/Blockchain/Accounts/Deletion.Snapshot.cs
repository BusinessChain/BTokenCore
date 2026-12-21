namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class Deletion
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      return new Dictionary<string, object>
      {
        ["iDCustomToken"] = IDCustomToken.EncodeIDCustomToken(),
        ["amount"] = Amount,
        ["reason"] = Reason,
        ["height"] = Height
      };
    }
  }
}
