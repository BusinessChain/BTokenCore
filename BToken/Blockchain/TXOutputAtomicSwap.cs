namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class TXOutputAtomicSwap : TXOutput
  {
    internal const int COUNT_BLOCKS_MAX = 100;

    internal const int LENGTH_SCRIPT_ATOMIC_SWAP = 5 + sizeof(long) + Crypto.LENGTH_HASH160 + sizeof(int) + Crypto.LENGTH_HASH160 + sizeof(int) + sizeof(int);

    internal static readonly byte[] PREFIX_ATOMIC_SWAP =
      [0x6A, LENGTH_SCRIPT_ATOMIC_SWAP - 2, (byte)'S', (byte)'W', (byte)'P'];

    internal long AmountBitcoin;
    internal byte[] IDAccountBitcoin;
    internal int HeightRefund;
    internal byte[] IDAccountRefund;
    internal int Depth;
    internal int DeadlinePayment;

    internal byte[] IDAtomicSwap;


    internal TXOutputAtomicSwap()
    {
    }

    internal TXOutputAtomicSwap(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_ATOMIC_SWAP.Length;

      AmountBitcoin = buffer.Read<long>(ref startIndex);
      IDAccountBitcoin = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      HeightRefund = buffer.Read<int>(ref startIndex);
      IDAccountRefund = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Depth = buffer.Read<int>(ref startIndex);
      DeadlinePayment = buffer.Read<int>(ref startIndex);
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_ATOMIC_SWAP,
        .. BitConverter.GetBytes(AmountBitcoin),
        .. IDAccountBitcoin,
        .. BitConverter.GetBytes(HeightRefund),
        .. IDAccountRefund,
        .. BitConverter.GetBytes(Depth),
        .. BitConverter.GetBytes(DeadlinePayment)];
    }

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
