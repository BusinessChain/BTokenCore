namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenAcceptance : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["iDCustomToken"] = IDCustomToken.BinaryToBase58Check();
      snapshotState["isRevocation"] = IsRevocation;

      return snapshotState;
    }
  }
}
