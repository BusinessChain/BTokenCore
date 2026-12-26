namespace BTokenCore;


public partial class TXOutputSettlement : TXOutput
{
  internal override Dictionary<string, object> GetSnapshotState()
  {
    Dictionary<string, object> snapshotState = base.GetSnapshotState();

    snapshotState["isPayment"] = IsPayment;
    snapshotState["iDAtomicSwap"] = IDAtomicSwap.ToHexString();

    if (IDAccountReceive != null)
      snapshotState["addressReceive"] = IDAccountReceive.BinaryToBase58Check();

    if (IsPayment)
      snapshotState["outputsPaid"] = OutputsPaid.Select(o => o.GetSnapshotState()).ToList();

    return snapshotState;
  }
}
