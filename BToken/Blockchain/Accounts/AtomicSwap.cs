using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class AtomicSwap
  {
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

    [BsonField]
    internal int HeightRefund;

    [BsonField]
    internal byte[] IDCustomToken;

    [BsonField]
    internal int HeightDeleted;


    internal AtomicSwap() { }
  }
}
