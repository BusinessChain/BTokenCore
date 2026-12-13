using System.Numerics;

namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class HeaderBToken : Header
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["hashAccounts"] = HashAccounts.ToHexString();
      snapshotState["hashAnchors"] = HashAnchors.ToHexString();

      return snapshotState;
    }
  }
}
