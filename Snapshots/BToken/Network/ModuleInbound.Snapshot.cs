namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    internal Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState;

      lock (Network.LOCK_Peers)
        snapshotState = new Dictionary<string, object>
        {
          ["queue"] = QueueInbound.Select(s => s.GetIP()).ToList()
        };

      snapshotState["countBoxes"] = CountBoxes;
      snapshotState["slotsSegments"] = SchedulerSegments.GetIPsSlotsActive();
      snapshotState["slotsBlocks"] = SchedulerBlocks.GetIPsSlotsActive();

      return snapshotState;
    }
  }
}
