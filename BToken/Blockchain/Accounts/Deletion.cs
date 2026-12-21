using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class Deletion
  {
    [BsonField]
    internal byte[] IDAccount;

    [BsonField]
    internal byte[] IDCustomToken;

    [BsonField]
    internal long Amount;

    [BsonField]
    internal string Reason;

    [BsonField]
    internal int Height;


    internal Deletion() { }
  }
}
