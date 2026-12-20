namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenCreation : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["iDCustomToken"] = Issuance.IDCustomToken.BinaryToBase58Check();
      snapshotState["name"] = Issuance.GetName();
      snapshotState["hashContract"] = Convert.ToHexString(Issuance.HashContract);

      return snapshotState;
    }
  }
}
