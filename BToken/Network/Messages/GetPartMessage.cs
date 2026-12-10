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

      byte[] blockNewest = inventory.Type == Inventory.InventoryType.MSG_BLOCK
        ? await blockchainBToken.RunLocked(() => blockchainBToken.GetBlockNewest(inventory.Hash))
        : null;

      bool isBlockNewestServable = blockNewest != null && indexStart >= 0 && indexStart < blockNewest.Length;

      if (inventory.Type == Inventory.InventoryType.MSG_BLOCK && !network.IsItemServable(inventory.Hash)
        || peer.Connection == Peer.ConnectionType.OUTBOUND && !isBlockNewestServable)
      {
        DOSMonitor.Decrement(1);
        await SendInventories(peer, NotFoundMessage.Command, [inventory]);
        return;
      }

      if (isBlockNewestServable)
      {
        if (!inventory.Hash.IsAllBytesEqual(HashBlockNewestServed))
        {
          DOSMonitor.Decrement(1);
          network.RecordBlockServed(inventory.Hash, peer.GetIP());
        }
        else if (indexStart >= IndexEndBlockNewestServed)
          DOSMonitor.Decrement(1);

        HashBlockNewestServed = inventory.Hash;
        IndexEndBlockNewestServed = indexStart + await PartMessage.SendPart(peer, inventory, blockNewest, indexStart, countBytesMax);
        return;
      }

      SchedulerSlots scheduler = inventory.Type switch
      {
        Inventory.InventoryType.MSG_SEGMENT_SWEEP => network.Inbound.SchedulerSegments,
        Inventory.InventoryType.MSG_BLOCK or Inventory.InventoryType.MSG_BLOCKS_COMPACT => network.Inbound.SchedulerBlocks,
        _ => throw new ProtocolException($"{Command} message requests inventory type {inventory.Type}, which is not sent in parts.")
      };

      SchedulerSlots.Slot slot = scheduler.TakeSlot((PeerBToken)peer, inventory, out int secondsWait);

      if (secondsWait == 0)
      {
        await ServePart(peer, scheduler, slot, inventory, indexStart, countBytesMax);
        return;
      }

      CancellationTokenRegistration registration = peer.CancellationDisposed.Token.Register(() => scheduler.ReleaseSlot(slot));

      await SlotWaitMessage.SendSlotWait(peer, secondsWait);

      ServePartQueued(peer, scheduler, slot, registration, inventory, indexStart, countBytesMax);
    }

    async Task ServePartQueued(Peer peer, SchedulerSlots scheduler, SchedulerSlots.Slot slot, CancellationTokenRegistration registration, Inventory inventory, int indexStart, int countBytesMax)
    {
      using (registration)
        try
        {
          await slot.Granted.Task;
          await ServePart(peer, scheduler, slot, inventory, indexStart, countBytesMax);
        }
        catch
        {
          if (!slot.Granted.Task.IsCanceled)
            peer.Dispose();
        }
    }

    async Task ServePart(Peer peer, SchedulerSlots scheduler, SchedulerSlots.Slot slot, Inventory inventory, int indexStart, int countBytesMax)
    {
      BlockchainBToken blockchainBToken = ((NetworkBToken)peer.Network).BlockchainBToken;

      try
      {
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
        }
        else
          await scheduler.SendPart(slot, item, indexStart, countBytesMax);
      }
      catch
      {
        scheduler.ReleaseSlot(slot);
        throw;
      }

      DOSMonitor.Decrement(1);
    }
  }
}
