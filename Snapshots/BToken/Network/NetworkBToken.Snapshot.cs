using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  List<(byte[] hash, List<(string iPPeer, int length)> parts)> BlocksRejected = new();
  List<(byte[] hash, List<string> iPsPeers)> BlocksServed = new();

  void RecordBlock(Inventory.InventoryType type, bool isItemValid, ItemPartial item)
  {
    if (type != Inventory.InventoryType.MSG_BLOCK)
      return;

    AddRecord(isItemValid ? BlocksDelivered : BlocksRejected, (item.Header.Hash, item.GetParts()));
  }

  void RecordBlockServed(byte[] hash, string iPPeer)
  {
    lock (BlocksServed)
    {
      (byte[] hash, List<string> iPsPeers) record = BlocksServed.Find(b => b.hash.IsAllBytesEqual(hash));

      if (record.hash == null)
        AddRecord(BlocksServed, (hash, [iPPeer]));
      else
        record.iPsPeers.Add(iPPeer);
    }
  }

  internal Dictionary<string, object> GetSnapshotInbound()
  {
    return Inbound?.GetSnapshotState();
  }

  internal async Task<Dictionary<string, object>> GetSnapshotOutbound()
  {
    return await BlockchainBToken.RunLocked(Outbound.GetSnapshotState).ConfigureAwait(false);
  }

  internal Dictionary<string, object> GetSnapshotSettingsInbound()
  {
    (bool isEnabledNextStart, int countBoxesNextStart) = GetSettingsInboundNextStart();

    return new Dictionary<string, object>
    {
      ["isInboundAllowed"] = IsInboundAllowed,
      ["isEnabled"] = Inbound != null,
      ["isEnabledNextStart"] = isEnabledNextStart,
      ["countBoxes"] = Inbound?.CountBoxes ?? 0,
      ["countBoxesNextStart"] = countBoxesNextStart,
      ["price"] = Inbound?.PriceLast,
      ["priceNext"] = Inbound?.PriceNext,
      ["heightPriceNext"] = Inbound?.HeightPriceNext,
      ["addressService"] = Inbound?.IDAccountService.BinaryToBase58Check(),
      ["feePerByteEstimate"] = GetFeePerByteEstimate()
    };
  }

  double? GetFeePerByteEstimate()
  {
    List<double> feesReported;

    lock (LOCK_Peers)
      feesReported = Peers
        .Select(p => ((PeerBToken)p).FeePerByteBlockNextReceived)
        .OfType<double>()
        .Order()
        .ToList();

    if (feesReported.Count == 0)
      return null;

    return (feesReported[(feesReported.Count - 1) / 2] + feesReported[feesReported.Count / 2]) / 2;
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksRejected()
  {
    return GetSnapshotBlocks(BlocksRejected);
  }

  internal List<Dictionary<string, object>> GetSnapshotBlocksServed()
  {
    return GetSnapshotSent(BlocksServed);
  }
}
