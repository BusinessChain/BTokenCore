using System.Numerics;

namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  internal partial class HeaderBitcoin : Header
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["nBits"] = NBits;
      snapshotState["unixTimeSeconds"] = UnixTimeSeconds;

      return snapshotState;
    }

    internal override uint GetUnixTimeSeconds()
    {
      return UnixTimeSeconds;
    }
  }
}
