using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class DatabaseDeletions
  {
    internal const string NAME_COLLECTION = "deletions";

    ILiteCollection<Deletion> Deletions;


    internal void Open(LiteDatabase liteDatabase)
    {
      Deletions = liteDatabase.GetCollection<Deletion>(NAME_COLLECTION);
      Deletions.EnsureIndex(nameof(Deletion.IDAccount));
      Deletions.EnsureIndex(nameof(Deletion.Height));
    }

    internal void Insert(TXOutputCustomTokenDeletion tXOutput, long amount, int height)
    {
      Deletions.Insert(new Deletion
      {
        IDAccount = tXOutput.IDAccountOrAtomicSwap,
        IDCustomToken = tXOutput.IDCustomToken,
        Amount = amount,
        Reason = tXOutput.Reason,
        Height = height
      });
    }

    internal List<Deletion> LoadDeletions(byte[] iDAccount)
    {
      return Deletions.Find(Query.EQ(nameof(Deletion.IDAccount), iDAccount)).ToList();
    }

    internal void Prune(int heightPrune)
    {
      Deletions.DeleteMany(Query.LT(nameof(Deletion.Height), heightPrune));
    }

    internal void RollBack(int height)
    {
      Deletions.DeleteMany(Query.EQ(nameof(Deletion.Height), height));
    }
  }
}
