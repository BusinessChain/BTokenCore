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
      snapshotState["countBlocksReservationExpires"] = CountBlocksReservationExpires;
      snapshotState["countBlocksRefund"] = CountBlocksRefund;

      if (IDCustomToken != null)
      {
        snapshotState["iDCustomToken"] = IDCustomToken.EncodeIDCustomToken();
        snapshotState["amount"] = Amount;
      }

      snapshotState["iD"] = ID.ToHexString();

      return snapshotState;
    }
  }
}
