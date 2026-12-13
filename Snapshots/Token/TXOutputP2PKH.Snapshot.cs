namespace BTokenCore;


public partial class TXOutputP2PKH : TXOutput
{
  internal override Dictionary<string, object> GetSnapshotState()
  {
    Dictionary<string, object> snapshotState = base.GetSnapshotState();

    snapshotState["value"] = Value;
    snapshotState["address"] = IDAccount.BinaryToBase58Check();

    return snapshotState;
  }
}
