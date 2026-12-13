namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputAtomicSwap : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["value"] = Value;
      snapshotState["amountBitcoin"] = AmountBitcoin;
      snapshotState["iDAccountBitcoin"] = IDAccountBitcoin.ToHexString();
      snapshotState["heightRefund"] = HeightRefund;
      snapshotState["addressRefund"] = IDAccountRefund.BinaryToBase58Check();
      snapshotState["depth"] = Depth;
      snapshotState["deadlinePayment"] = DeadlinePayment;

      snapshotState["iDAtomicSwap"] = IDAtomicSwap.ToHexString();

      return snapshotState;
    }
  }
}
