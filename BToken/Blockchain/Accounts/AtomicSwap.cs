using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class AtomicSwap
  {
    internal const int LENGTH_ATOMIC_SWAP = 64;

    [BsonId]
    internal byte[] ID;

    [BsonField]
    internal long Value;

    [BsonField]
    internal long AmountBitcoin;

    [BsonField]
    internal byte[] IDAccountRefund;

    [BsonField]
    internal int CountBlocksReservationExpires;

    [BsonField]
    internal int HeightCreated;


    internal AtomicSwap() { }
  }
}
