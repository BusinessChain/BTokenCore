namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputAtomicSwap : TXOutput
  {
    internal const int COUNT_BLOCKS_REFUND_MIN = 3;

    internal const int COUNT_BLOCKS_REFUND_MAX = 144;

    internal const int COUNT_BLOCKS_RESERVATION_EXPIRES_MAX = 24;

    internal const int COUNT_BLOCKS_OPEN_MAX = COUNT_BLOCKS_REFUND_MAX + COUNT_BLOCKS_RESERVATION_EXPIRES_MAX - 1;

    internal const int COUNT_BLOCKS_LISTED_FINISHED = 144;

    internal const int LENGTH_SCRIPT_ATOMIC_SWAP = 5 + sizeof(long) + 2 * sizeof(int);

    internal static readonly byte[] PREFIX_ATOMIC_SWAP =
      [0x6A, LENGTH_SCRIPT_ATOMIC_SWAP - 2, (byte)'S', (byte)'W', (byte)'P'];

    internal const int LENGTH_SCRIPT_ATOMIC_SWAP_CUSTOM_TOKEN = LENGTH_SCRIPT_ATOMIC_SWAP + Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_ATOMIC_SWAP_CUSTOM_TOKEN =
      [0x6A, LENGTH_SCRIPT_ATOMIC_SWAP_CUSTOM_TOKEN - 2, (byte)'S', (byte)'W', (byte)'P'];

    internal long AmountBitcoin;
    internal int CountBlocksReservationExpires;
    internal int CountBlocksRefund;
    internal byte[] IDCustomToken;
    internal long Amount;

    internal byte[] ID;


    internal TXOutputAtomicSwap()
    {
    }

    internal TXOutputAtomicSwap(byte[] buffer, ref int startIndex, bool isCustomToken)
    {
      startIndex += PREFIX_ATOMIC_SWAP.Length;

      AmountBitcoin = buffer.Read<long>(ref startIndex);
      CountBlocksReservationExpires = buffer.Read<int>(ref startIndex);
      CountBlocksRefund = buffer.Read<int>(ref startIndex);

      if (!isCustomToken)
        return;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal void Serialize()
    {
      Script = [
        .. IDCustomToken == null ? PREFIX_ATOMIC_SWAP : PREFIX_ATOMIC_SWAP_CUSTOM_TOKEN,
        .. BitConverter.GetBytes(AmountBitcoin),
        .. BitConverter.GetBytes(CountBlocksReservationExpires),
        .. BitConverter.GetBytes(CountBlocksRefund)];

      if (IDCustomToken != null)
        Script = [.. Script, .. IDCustomToken, .. BitConverter.GetBytes(Amount)];
    }
  }
}
