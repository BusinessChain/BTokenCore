namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputNote : TXOutput
  {
    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["kind"] = Kind;
      snapshotState["iDAtomicSwap"] = IDAtomicSwap.ToHexString();

      if (Kind != KIND_EXPIRY)
        snapshotState["address"] = IDAccount.BinaryToBase58Check();

      if (IsCredit())
        snapshotState["amount"] = Amount;

      return snapshotState;
    }
  }
}
