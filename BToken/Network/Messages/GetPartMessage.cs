namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class GetPartMessage : NetworkMessage
  {
    internal const string Command = "getpart";

    const int SIZE_BUFFER_PAYLOAD = Inventory.LENGTH + 2 * sizeof(int);

    byte[] HashBlockNewestServed;
    int IndexEndBlockNewestServed;


    internal GetPartMessage()
      : base(SIZE_BUFFER_PAYLOAD, GetDataMessage.MAX_LEVEL_DOS, GetDataMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendGetPart(Peer peer, Inventory inventory, int indexStart, int countBytesMax)
    {
      byte[] payload = [.. inventory.GetBytes(), .. BitConverter.GetBytes(indexStart), .. BitConverter.GetBytes(countBytesMax)];

      await peer.SocketCommunication.SendMessage(Command, payload.Length, payload);
    }

    internal override async Task Run(Peer peer)
    {
      if (LengthDataPayload != SIZE_BUFFER_PAYLOAD)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {SIZE_BUFFER_PAYLOAD}.");

      int index = 0;

      Inventory inventory = Inventory.Parse(Payload, ref index);
      int indexStart = Payload.Read<int>(ref index);
      int countBytesMax = Payload.Read<int>(ref index);

      if (countBytesMax <= 0)
        throw new ProtocolException($"{Command} message requests {countBytesMax} bytes.");

      NetworkBToken network = (NetworkBToken)peer.Network;
      BlockchainBToken blockchainBToken = network.BlockchainBToken;

      SchedulerSlots scheduler = inventory.Type switch
      {
        Inventory.InventoryType.MSG_SEGMENT_SWEEP => network.SchedulerSegments,
        Inventory.InventoryType.MSG_BLOCK or Inventory.InventoryType.MSG_BLOCKS_COMPACT => network.SchedulerBlocks,
        _ => throw new ProtocolException($"{Command} message requests inventory type {inventory.Type}, which is not sent in parts.")
      };

      if (inventory.Type == Inventory.InventoryType.MSG_BLOCK ? !network.IsItemServable(inventory.Hash) : network.ConfigurationNetwork.IsClient)
      {
        DOSMonitor.Decrement(1);
        await SendInventories(peer, NotFoundMessage.Command, [inventory]);
        return;
      }

      if (inventory.Type == Inventory.InventoryType.MSG_BLOCK
        && await blockchainBToken.RunLocked(() => blockchainBToken.GetBlockNewest(inventory.Hash)) is byte[] blockNewest
        && indexStart >= 0 && indexStart < blockNewest.Length)
      {
        if (!inventory.Hash.IsAllBytesEqual(HashBlockNewestServed) || indexStart >= IndexEndBlockNewestServed)
          DOSMonitor.Decrement(1);

        HashBlockNewestServed = inventory.Hash;
        IndexEndBlockNewestServed = indexStart + await PartMessage.SendPart(peer, inventory, blockNewest, indexStart, countBytesMax);
        return;
      }

      SchedulerSlots.Slot slot = scheduler.TakeSlot((PeerBToken)peer, inventory, out int secondsWait);
      bool isQueued = secondsWait > 0;

      if (!isQueued)
        DOSMonitor.Decrement(1);

      try
      {
        if (isQueued)
        {
          using CancellationTokenRegistration registration = peer.CancellationDisposed.Token.Register(() => scheduler.ReleaseSlot(slot));

          await SlotWaitMessage.SendSlotWait(peer, secondsWait);
          await slot.Granted.Task;
        }

        peer.CancellationDisposed.Token.ThrowIfCancellationRequested();

        byte[] item = slot.Item ?? await blockchainBToken.RunLocked(() => slot.Item = inventory.Type switch
        {
          Inventory.InventoryType.MSG_SEGMENT_SWEEP => blockchainBToken.GetSegmentSweptByBlock(inventory.Hash),
          Inventory.InventoryType.MSG_BLOCK => blockchainBToken.GetBlock(inventory.Hash)?.Buffer,
          _ => blockchainBToken.GetBlocksCompactSerialized(inventory.Hash, COUNT_MAX_BLOCKS_COMPACT, BlockchainBToken.SIZE_BLOCK_MAX)
        });

        if (item == null || indexStart < 0 || indexStart >= item.Length)
        {
          scheduler.ReleaseSlot(slot);
          await SendInventories(peer, NotFoundMessage.Command, [inventory]);
          return;
        }

        await scheduler.SendPart(slot, item, indexStart, countBytesMax);
      }
      catch
      {
        scheduler.ReleaseSlot(slot);
        throw;
      }

      if (isQueued)
        DOSMonitor.Decrement(1);
    }
  }
}
