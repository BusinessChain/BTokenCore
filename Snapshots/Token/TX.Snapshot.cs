namespace BTokenCore;

public abstract partial class TX
{
  internal virtual Dictionary<string, object> GetSnapshotState()
  {
    return new Dictionary<string, object>
    {
      ["hash"] = Hash.ToHexString(),
      ["fee"] = Fee,
      ["lockTime"] = LockTime,
      ["outputs"] = TXOutputs.Select(o => o.GetSnapshotState()).ToList()
    };
  }
}
