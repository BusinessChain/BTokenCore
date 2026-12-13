using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class AtomicSwap
  {
    internal const int LENGTH_ATOMIC_SWAP = 92;

    [BsonId]
    internal byte[] ID;

    [BsonField]
    internal long Value;

    [BsonField]
    internal long AmountBitcoin;

    [BsonField]
    internal byte[] IDAccountBitcoin;

    [BsonField]
    internal int HeightRefund;

    [BsonField]
    internal byte[] IDAccountRefund;

    [BsonField]
    internal int Depth;

    [BsonField]
    internal int DeadlinePayment;

    [BsonField]
    internal int HeightCreated;


    internal AtomicSwap() { }
  }
}
