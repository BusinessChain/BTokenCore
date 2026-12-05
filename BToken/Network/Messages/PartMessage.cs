namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class PartMessage : NetworkMessage
  {
    internal const string Command = "part";

    internal const int LENGTH_HEADER = Inventory.LENGTH + 2 * sizeof(int);
    const int COUNT_MAX_ACCOUNTS = 1_000_000;
    const int LENGTH_MAX_SEGMENT = 9 + COUNT_MAX_ACCOUNTS * BlockchainBToken.Account.LENGTH_ACCOUNT;
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;


    internal PartMessage()
      : base(0, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal override int GetLengthPayloadMax(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;

      if (!peerBToken.IsPartRequested())
        return 0;

      return LENGTH_HEADER + peerBToken.CountBytesPartRequested;
    }

    internal static async Task<int> SendPart(Peer peer, Inventory inventory, byte[] item, int indexStart, int countBytesMax)
    {
      int countBytes = Math.Min(item.Length - indexStart, Math.Min(countBytesMax, COUNT_BYTES_MAX_PART));

      byte[] header = [
        .. inventory.GetBytes(),
        .. BitConverter.GetBytes(indexStart),
        .. BitConverter.GetBytes(item.Length)];

      await peer.SocketCommunication.SendMessage(Command, header.Length, header, item.AsMemory(indexStart, countBytes));

      return countBytes;
    }

    internal override async Task Run(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;
      Inventory inventoryRequested = peerBToken.InventoryRequested;

      if (!peerBToken.IsPartRequested())
        throw new ProtocolException($"Received unrequested {Command} message.");

      if (LengthDataPayload <= LENGTH_HEADER)
        throw new ProtocolException($"{Command} message holds no part of an item.");

      int index = 0;

      Inventory inventory = Inventory.Parse(Payload, ref index);
      int indexStart = Payload.Read<int>(ref index);
      int lengthItem = Payload.Read<int>(ref index);
      int countBytes = LengthDataPayload - index;

      if (!inventory.IsEqual(inventoryRequested) || indexStart != peerBToken.IndexPartRequested)
        throw new ProtocolException($"{Command} message does not answer the request for index {peerBToken.IndexPartRequested} of {inventoryRequested.Type} {inventoryRequested.Hash.ToHexString()}.");

      int lengthItemMax = inventory.Type == Inventory.InventoryType.MSG_SEGMENT_SWEEP ? LENGTH_MAX_SEGMENT : BlockchainBToken.SIZE_BLOCK_MAX;

      if (lengthItem > lengthItemMax || indexStart + countBytes > lengthItem)
        throw new ProtocolException($"{Command} message for {inventory.Type} {inventory.Hash.ToHexString()} has invalid item length {lengthItem}.");

      BlockMessageBToken blockMessage = (BlockMessageBToken)peer.MessagesByCommand[BlockMessage.Command];

      blockMessage.RegisterPartReceived(peerBToken, countBytes);

      DOSMonitor.Decrement(1);

      if (inventory.Type == Inventory.InventoryType.MSG_BLOCKS_COMPACT)
        await blockMessage.AddPartBlocksCompact(peerBToken, lengthItem, Payload, index, countBytes);
      else
      {
        BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;

        List<string> iPsCulprit = inventory.Type == Inventory.InventoryType.MSG_BLOCK
          ? await blockMessage.AddPartBlock(peerBToken, indexStart, lengthItem, Payload, index, countBytes)
          : await blockchainBToken.RunLocked(() => blockchainBToken.TryAddPartSweep(inventory.Hash, indexStart, lengthItem, Payload, index, countBytes, peer.GetIP()));

        ((NetworkBToken)peer.Network).DisconnectPeers(iPsCulprit);

        if (iPsCulprit.Contains(peer.GetIP()))
          return;
      }

      await blockMessage.RequestBlockNext(peer);
    }
  }
}
