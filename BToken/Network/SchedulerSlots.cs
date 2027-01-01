namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected class SchedulerSlots
  {
    internal class Slot
    {
      internal PeerBToken Peer;
      internal Inventory Inventory;
      internal byte[] Item;
      internal bool IsClockStarted;
      internal bool IsElapsed;
      internal bool IsSending;
      internal TaskCompletionSource Granted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    object LOCK_Slots = new();
    List<Slot> Slots = new();
    List<Slot> QueueSlots = new();
    int CountSlots;


    internal SchedulerSlots(int countSlots)
    {
      CountSlots = countSlots;
    }

    internal Slot TakeSlot(PeerBToken peer, Inventory inventory, out int secondsWait)
    {
      secondsWait = 0;

      lock (LOCK_Slots)
      {
        Slot slot = Slots.Find(s => s.Peer == peer);

        if (slot != null)
        {
          if (slot.Inventory.IsEqual(inventory))
          {
            slot.IsElapsed = false;
            return slot;
          }

          EndSlot(slot);
        }

        slot = new Slot { Peer = peer, Inventory = inventory };

        int indexQueued = QueueSlots.FindIndex(s => s.Peer == peer);

        if (indexQueued >= 0)
        {
          QueueSlots[indexQueued].Granted.TrySetCanceled();
          QueueSlots[indexQueued] = slot;
          secondsWait = GetSecondsWait(indexQueued + 1, CountSlots);

          return slot;
        }

        if (QueueSlots.Count == 0)
        {
          if (Slots.Count == CountSlots)
            Slots.Remove(Slots.Find(s => s.IsElapsed));

          if (Slots.Count < CountSlots)
          {
            Slots.Add(slot);
            return slot;
          }
        }

        QueueSlots.Add(slot);
        secondsWait = GetSecondsWait(QueueSlots.Count, CountSlots);

        return slot;
      }
    }

    internal List<string> GetIDsSlotsActive()
    {
      lock (LOCK_Slots)
        return Slots.Where(s => !s.IsElapsed).Select(s => s.Peer.SocketCommunication.GetEndPoint()).ToList();
    }

    internal static int GetSecondsWait(int countSlotsQueued, int countSlots)
    {
      return ((countSlotsQueued - 1) / countSlots + 1) * SECONDS_SLOT;
    }

    void EndSlot(Slot slot)
    {
      lock (LOCK_Slots)
      {
        if (!Slots.Remove(slot) || QueueSlots.Count == 0)
          return;

        Slot slotNext = QueueSlots[0];
        QueueSlots.RemoveAt(0);

        Slots.Add(slotNext);
        slotNext.Granted.SetResult();
      }
    }

    internal void ReleaseSlot(Slot slot)
    {
      lock (LOCK_Slots)
        if (QueueSlots.Remove(slot))
          slot.Granted.TrySetCanceled();
        else
          EndSlot(slot);
    }

    internal async Task SendPart(Slot slot, byte[] item, int indexStart, int countBytesMax)
    {
      lock (LOCK_Slots)
      {
        if (!slot.IsClockStarted)
        {
          slot.IsClockStarted = true;
          EndSlotElapsed(slot);
        }

        slot.IsSending = true;
      }

      try
      {
        await PartMessage.SendPart(slot.Peer, slot.Inventory, item, indexStart, countBytesMax);
      }
      finally
      {
        slot.IsSending = false;
      }
    }

    async Task EndSlotElapsed(Slot slot)
    {
      await Task.Delay(TimeSpan.FromSeconds(SECONDS_SLOT)).ConfigureAwait(false);

      bool isSending;

      lock (LOCK_Slots)
      {
        if (!Slots.Contains(slot))
          return;

        isSending = slot.IsSending;

        if (isSending || QueueSlots.Count > 0)
          EndSlot(slot);
        else
        {
          slot.IsElapsed = true;
          slot.IsClockStarted = false;
        }
      }

      if (isSending)
        slot.Peer.Dispose();
    }

    internal void DropItemsRolledBack(Block block)
    {
      lock (LOCK_Slots)
        foreach (Slot slot in Slots)
          if (slot.Inventory.Hash.IsAllBytesEqual(block.Header.Hash))
            slot.Item = null;
    }
  }
}
