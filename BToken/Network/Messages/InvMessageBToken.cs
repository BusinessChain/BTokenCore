namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class InvMessageBToken : InvMessage
  {
    internal override async Task Run(Peer peer)
    {
      int startIndex = 0;

      int inventoryCount = VarInt.GetInt(Payload, ref startIndex);

      PeerBToken peerBToken = (PeerBToken)peer;

      List<byte[]> hashesTX = new();

      for (int i = 0; i < inventoryCount; i++)
      {
        Inventory inventory = Inventory.Parse(Payload, ref startIndex);

        if (inventory.Type != Inventory.InventoryType.MSG_TX)
          continue;

        lock (peerBToken.HashesTXQueued)
          peerBToken.HashesTXQueued.Remove(inventory.Hash);

        if (RangeTXMessage.IsHashInRange(inventory.Hash, peerBToken.RangeTXSent))
          hashesTX.Add(inventory.Hash);
      }

      BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;

      List<byte[]> hashesTXToRequest = await blockchainBToken.RunLocked(() => blockchainBToken.GetHashesTXToRequest(hashesTX));

      await peerBToken.RequestTXs(hashesTXToRequest);
    }
  }
}
