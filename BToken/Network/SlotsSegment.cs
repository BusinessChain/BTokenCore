namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class SlotSegment
  {
    internal PeerBToken Peer;
    internal byte[] HashBlock;
    internal byte[] Segment;
    internal bool IsClockStarted;
    internal bool IsElapsed;
    internal bool IsSending;
    internal TaskCompletionSource Granted = new(TaskCreationOptions.RunContinuationsAsynchronously);
  }

  object LOCK_SlotsSegment = new();
  List<SlotSegment> SlotsSegment = new();
  List<SlotSegment> QueueSlotsSegment = new();


  SlotSegment TakeSlotSegment(PeerBToken peer, byte[] hashBlock, out int secondsWait)
  {
    secondsWait = 0;

    lock (LOCK_SlotsSegment)
    {
      SlotSegment slot = SlotsSegment.Find(s => s.Peer == peer);

      if (slot != null)
      {
        if (slot.HashBlock.IsAllBytesEqual(hashBlock))
        {
          slot.IsElapsed = false;
          return slot;
        }

        EndSlotSegment(slot);
      }

      slot = new SlotSegment { Peer = peer, HashBlock = hashBlock };

      if (QueueSlotsSegment.Count == 0)
      {
        if (SlotsSegment.Count == COUNT_MAX_SEGMENTS_SENT)
          SlotsSegment.Remove(SlotsSegment.Find(s => s.IsElapsed));

        if (SlotsSegment.Count < COUNT_MAX_SEGMENTS_SENT)
        {
          SlotsSegment.Add(slot);
          return slot;
        }
      }

      QueueSlotsSegment.Add(slot);
      secondsWait = ((QueueSlotsSegment.Count - 1) / COUNT_MAX_SEGMENTS_SENT + 1) * SECONDS_SLOT_SEGMENT;

      return slot;
    }
  }

  void EndSlotSegment(SlotSegment slot)
  {
    lock (LOCK_SlotsSegment)
    {
      if (!SlotsSegment.Remove(slot) || QueueSlotsSegment.Count == 0)
        return;

      SlotSegment slotNext = QueueSlotsSegment[0];
      QueueSlotsSegment.RemoveAt(0);

      SlotsSegment.Add(slotNext);
      slotNext.Granted.SetResult();
    }
  }

  void ReleaseSlotSegment(SlotSegment slot)
  {
    lock (LOCK_SlotsSegment)
      if (QueueSlotsSegment.Remove(slot))
        slot.Granted.TrySetCanceled();
      else
        EndSlotSegment(slot);
  }

  async Task SendPartSegment(SlotSegment slot, byte[] payload)
  {
    lock (LOCK_SlotsSegment)
    {
      if (!slot.IsClockStarted)
      {
        slot.IsClockStarted = true;
        EndSlotSegmentElapsed(slot);
      }

      slot.IsSending = true;
    }

    try
    {
      await slot.Peer.SocketCommunication.SendMessage(AccountsMessage.CommandSegment, payload.Length, payload);
    }
    finally
    {
      slot.IsSending = false;
    }
  }

  async Task EndSlotSegmentElapsed(SlotSegment slot)
  {
    await Task.Delay(TimeSpan.FromSeconds(SECONDS_SLOT_SEGMENT)).ConfigureAwait(false);

    bool isSending;

    lock (LOCK_SlotsSegment)
    {
      if (!SlotsSegment.Contains(slot))
        return;

      isSending = slot.IsSending;

      if (isSending || QueueSlotsSegment.Count > 0)
        EndSlotSegment(slot);
      else
      {
        slot.IsElapsed = true;
        slot.IsClockStarted = false;
      }
    }

    if (isSending)
      slot.Peer.Dispose();
  }

  void DropSegmentsSlotRolledBack(Block block)
  {
    lock (LOCK_SlotsSegment)
      foreach (SlotSegment slot in SlotsSegment)
        if (slot.HashBlock.IsAllBytesEqual(block.Header.Hash))
          slot.Segment = null;
  }
}
