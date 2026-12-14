namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputAtomicSwap : TXOutput
  {
    internal const int COUNT_BLOCKS_REFUND = 6;

    internal const int COUNT_BLOCKS_DEADLINE_MAX = 24;

    internal const int COUNT_ATOMIC_SWAPS_MAX = 10000;

    internal const int LENGTH_SCRIPT_ATOMIC_SWAP = 5 + sizeof(long) + Crypto.LENGTH_HASH160 + sizeof(int);

    internal static readonly byte[] PREFIX_ATOMIC_SWAP =
      [0x6A, LENGTH_SCRIPT_ATOMIC_SWAP - 2, (byte)'S', (byte)'W', (byte)'P'];

    internal long AmountBitcoin;
    internal byte[] IDAccountBitcoin;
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
      DeadlinePayment = buffer.Read<int>(ref startIndex);
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_ATOMIC_SWAP,
        .. BitConverter.GetBytes(AmountBitcoin),
        .. IDAccountBitcoin,
        .. BitConverter.GetBytes(DeadlinePayment)];
    }
  }
}
