namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputAtomicSwap : TXOutput
  {
    internal const int COUNT_BLOCKS_REFUND = 6;

    internal const int COUNT_BLOCKS_RESERVATION_EXPIRES_MAX = 24;

    internal const int COUNT_BLOCKS_OPEN_MAX = COUNT_BLOCKS_REFUND + COUNT_BLOCKS_RESERVATION_EXPIRES_MAX - 1;

    internal const int COUNT_BLOCKS_LISTED_FINISHED = 6;

    internal const int LENGTH_SCRIPT_ATOMIC_SWAP = 5 + sizeof(long) + sizeof(int);

    internal static readonly byte[] PREFIX_ATOMIC_SWAP =
      [0x6A, LENGTH_SCRIPT_ATOMIC_SWAP - 2, (byte)'S', (byte)'W', (byte)'P'];

    internal long AmountBitcoin;
    internal int CountBlocksReservationExpires;

    internal byte[] ID;


    internal TXOutputAtomicSwap()
    {
    }

    internal TXOutputAtomicSwap(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_ATOMIC_SWAP.Length;

      AmountBitcoin = buffer.Read<long>(ref startIndex);
      CountBlocksReservationExpires = buffer.Read<int>(ref startIndex);
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_ATOMIC_SWAP,
        .. BitConverter.GetBytes(AmountBitcoin),
        .. BitConverter.GetBytes(CountBlocksReservationExpires)];
    }
  }
}
