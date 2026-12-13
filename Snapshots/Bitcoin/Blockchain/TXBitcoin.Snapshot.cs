using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  internal partial class TXBitcoin : TX
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["inputs"] = Inputs.Select(i => new Dictionary<string, object>
      {
        ["tXIDOutput"] = i.TXIDOutput.ToHexString(),
        ["indexOutput"] = i.IndexOutput
      }).ToList();

      return snapshotState;
    }
  }
}
