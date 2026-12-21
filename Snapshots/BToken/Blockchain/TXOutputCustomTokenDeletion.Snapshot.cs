namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenDeletion : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["iDCustomToken"] = IDCustomToken.EncodeIDCustomToken();
      snapshotState["addressDeletion"] = IDAccountOrAtomicSwap.BinaryToBase58Check();
      snapshotState["reason"] = Reason;

      return snapshotState;
    }
  }
}
