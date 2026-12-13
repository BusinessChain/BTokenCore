namespace BTokenCore;


internal partial class Network
{
  internal partial class DOSMonitor
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      return new() { ["level"] = GetLevelDrained(DateTime.UtcNow), ["levelMax"] = MaxLevel };
    }
  }
}
