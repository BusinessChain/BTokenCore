namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class NotFoundMessageBToken : NotFoundMessage
  {
    internal override async Task Run(Peer peer)
    {
      int startIndex = 0;

      int inventoryCount = VarInt.GetInt(Payload, ref startIndex);
      int startIndexInventories = startIndex;

      Inventory inventory = Inventory.Parse(Payload, ref startIndex);

      if (inventory.Type == Inventory.InventoryType.MSG_SEGMENT_SWEEP || inventory.Type == Inventory.InventoryType.MSG_BLOCKS_COMPACT)
      {
        if (peer.StateCurrent != Peer.StateProtocol.AccountsDownload && peer.StateCurrent != Peer.StateProtocol.BlocksCompactDownload)
          return;

        DOSMonitor.Decrement(1);

        peer.HashesRefused.Add(inventory.Hash);

        peer.StateCurrent = Peer.StateProtocol.Idle;
        return;
      }

      if (inventory.Type == Inventory.InventoryType.MSG_TX)
      {
        startIndex = startIndexInventories;
        List<byte[]> hashesTXAnswered = new();

        Dictionary<byte[], DateTime> hashesTXRequested = ((PeerBToken)peer).HashesTXRequested;

        lock (hashesTXRequested)
          for (int i = 0; i < inventoryCount; i++)
          {
            byte[] hashTX = Inventory.Parse(Payload, ref startIndex).Hash;

            if (hashesTXRequested.Remove(hashTX))
              hashesTXAnswered.Add(hashTX);
          }

        if (hashesTXAnswered.Count > 0)
        {
          DOSMonitor.Decrement(1);

          ((NetworkBToken)peer.Network).LeaveDownloadsTX((PeerBToken)peer, hashesTXAnswered);
        }

        return;
      }

      await base.Run(peer);
    }
  }
}
