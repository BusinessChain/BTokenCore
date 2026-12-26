namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomToken : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["iDCustomToken"] = IDCustomToken.EncodeIDCustomToken();
      snapshotState["address"] = IDAccount.BinaryToBase58Check();
      snapshotState["amount"] = Amount;

      if (KeyPublicReceive != null)
        snapshotState["heightDeadline"] = HeightDeadline;

      return snapshotState;
    }
  }
}
