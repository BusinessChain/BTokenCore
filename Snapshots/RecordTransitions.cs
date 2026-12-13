namespace BTokenCore;

public partial class Node
{
  internal class RecordTransitions
  {
    List<(string nameToken, string kind, List<byte[]> hashes)> TransitionsReorg;
    byte[] HashTipReorgLast;
    List<(string nameToken, string kind, List<byte[]> hashes)> TransitionsReorgLast;


    internal RecordTransitions(List<Blockchain> blockchains)
    {
      foreach (Blockchain blockchain in blockchains)
      {
        blockchain.OnTransition += (kind, hashes) => Add(blockchain.NameToken, kind, hashes);
        blockchain.OnUnlocking += () => CloseReorg(blockchain);
      }
    }

    void Add(string nameToken, string kind, List<byte[]> hashes)
    {
      if (kind == Blockchain.KIND_ROLLBACK_STARTED)
        TransitionsReorg ??= new();
      else
        TransitionsReorg?.Add((nameToken, kind, hashes));
    }

    void CloseReorg(Blockchain blockchain)
    {
      if (TransitionsReorg == null)
        return;

      HashTipReorgLast = blockchain.GetHashTip();
      TransitionsReorgLast = TransitionsReorg;
      TransitionsReorg = null;
    }

    internal Dictionary<string, object> GetSnapshotState()
    {
      if (HashTipReorgLast == null)
        return null;

      return new Dictionary<string, object>
      {
        ["hashTip"] = HashTipReorgLast.ToHexString(),
        ["transitions"] = TransitionsReorgLast.Select(t => new Dictionary<string, object>
        {
          ["chain"] = t.nameToken,
          ["kind"] = t.kind,
          ["hashes"] = t.hashes.Select(h => h.ToHexString()).ToList()
        }).ToList()
      };
    }
  }
}
