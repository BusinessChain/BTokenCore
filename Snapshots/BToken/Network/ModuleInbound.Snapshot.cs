namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      return new Dictionary<string, object>
      {
        ["queue"] = new List<string>(),
        ["countBoxes"] = CountBoxes,
        ["slotsSegments"] = SchedulerSegments.GetIPsSlotsActive(),
        ["slotsBlocks"] = SchedulerBlocks.GetIPsSlotsActive()
      };
    }
  }
}
