namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class GetDataMessageBToken : GetDataMessage
  {
    HashSet<byte[]> HashesBlocksCompactServed = new(new EqualityComparerByteArray());


    protected override async Task ServeInventoryToken(Peer peer, Inventory inventory)
    {
      DOSMonitor.Increment(1);

      BlockchainBToken blockchainBToken = ((PeerBToken)peer).BlockchainBToken;

      byte[] payload = peer.Network.ConfigurationNetwork.IsClient
        ? null
        : await blockchainBToken.RunLocked(() =>
          blockchainBToken.GetBlocksCompactSerialized(inventory.Hash, BlocksCompactMessage.COUNT_MAX_BLOCKS_COMPACT, peer.MessagesByCommand[BlocksCompactMessage.Command].LengthPayloadMax));

      if (payload == null)
      {
        await SendInventories(peer, NotFoundMessage.Command, [inventory]);
        return;
      }

      if (HashesBlocksCompactServed.Add(inventory.Hash))
        DOSMonitor.Decrement(1);

      await peer.SocketCommunication.SendMessage(BlocksCompactMessage.Command, payload.Length, payload);
    }
  }
}
