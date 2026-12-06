namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class ModuleInboundBToken : ModuleInbound
  {
    const int COUNT_MAX_CONNECTIONS = 250;
    internal static readonly int SecondsWaitMax = SchedulerSlots.GetSecondsWait(COUNT_MAX_CONNECTIONS - COUNT_SLOTS);

    internal SchedulerSlots SchedulerSegments = new();
    internal SchedulerSlots SchedulerBlocks = new();


    internal ModuleInboundBToken(NetworkBToken network)
      : base(network, COUNT_MAX_CONNECTIONS)
    {
      network.BlockchainBToken.OnBlockRolledBack += SchedulerSegments.DropItemsRolledBack;
    }

    internal override Dictionary<string, object> GetSnapshotState()
    {
      Dictionary<string, object> snapshotState = base.GetSnapshotState();

      snapshotState["slotsSegments"] = SchedulerSegments.GetIPsSlotsActive();
      snapshotState["slotsBlocks"] = SchedulerBlocks.GetIPsSlotsActive();

      return snapshotState;
    }
  }
}
