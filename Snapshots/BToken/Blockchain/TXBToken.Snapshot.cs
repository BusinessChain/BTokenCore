namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXBToken : TX
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      if (KeyPublic.Any(b => b != 0))
        snapshotState["addressSource"] = IDAccountSource.BinaryToBase58Check();

      return snapshotState;
    }
  }
}
