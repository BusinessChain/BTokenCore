namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenAcceptance : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["iDCustomToken"] = IDCustomToken.EncodeIDCustomToken();
      snapshotState["isRevocation"] = IsRevocation;

      if (IDAccountOffering != null)
      {
        snapshotState["address"] = IDAccountOffering.BinaryToBase58Check();
        snapshotState["amount"] = Amount;
      }

      return snapshotState;
    }
  }
}
