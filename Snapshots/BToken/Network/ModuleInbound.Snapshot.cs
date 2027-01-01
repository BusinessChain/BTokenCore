namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      return new Dictionary<string, object>
      {
        ["countBoxes"] = CountBoxes,
        ["slotsSegments"] = SchedulerSegments.GetIDsSlotsActive(),
        ["slotsBlocks"] = SchedulerBlocks.GetIDsSlotsActive()
      };
    }
  }
}
