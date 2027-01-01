using System.Net;


namespace BTokenCore;

internal abstract partial class Network
{
  protected HashSet<byte[]> HashesOwn = new(new EqualityComparerByteArray());
  const int COUNT_MAX_RECORDS = 16;
  protected List<(byte[] hash, List<(string iPPeer, int length)> parts)> BlocksDelivered = new();
  protected List<(byte[] hash, List<string> iPsPeers)> TXsSent = new();

  protected static void AddRecord<T>(List<T> records, T record)
  {
    lock (records)
    {
      records.Add(record);

      if (records.Count > COUNT_MAX_RECORDS)
        records.RemoveAt(0);
    }
  }

  void RecordTXSent(byte[] hash, string iPPeer)
  {
    lock (LOCK_Peers)
      if (HashesOwn.Contains(hash))
        AddRecord(TXsSent, (hash, [iPPeer]));
  }

  internal List<Dictionary<string, object>> GetSnapshotState()
  {
    lock (LOCK_Peers)
      return Peers.Select(peer => new Dictionary<string, object>
      {
        ["iD"] = peer.SocketCommunication.GetEndPoint(),
        ["ip"] = peer.GetIP(),
        ["connection"] = peer.Connection.ToString(),
        ["stateCurrent"] = peer.StateCurrent.ToString(),
        ["isDisposed"] = peer.IsDisposed,
        ["timeConnected"] = peer.TimeConnected.ToString("o"),
        ["messages"] = peer.MessagesByCommand.ToDictionary(m => m.Key, m => m.Value.DOSMonitor.GetSnapshotState())
      }).ToList();
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksDelivered()
  {
    return GetSnapshotBlocks(BlocksDelivered);
  }

  protected static List<Dictionary<string, object>> GetSnapshotBlocks(List<(byte[] hash, List<(string iPPeer, int length)> parts)> blocks)
  {
    lock (blocks)
      return blocks.Select(b => new Dictionary<string, object>
      {
        ["hash"] = b.hash.ToHexString(),
        ["parts"] = b.parts.Select(p => new Dictionary<string, object>
        {
          ["ip"] = p.iPPeer,
          ["length"] = p.length
        }).ToList()
      }).ToList();
  }

  internal List<Dictionary<string, object>> GetSnapshotTXsSent()
  {
    return GetSnapshotSent(TXsSent);
  }

  protected static List<Dictionary<string, object>> GetSnapshotSent(List<(byte[] hash, List<string> iPsPeers)> records)
  {
    lock (records)
      return records.Select(r => new Dictionary<string, object>
      {
        ["hash"] = r.hash.ToHexString(),
        ["ips"] = r.iPsPeers.ToList()
      }).ToList();
  }
}
