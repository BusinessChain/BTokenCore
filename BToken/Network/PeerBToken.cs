namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected class PeerBToken : Peer
  {
    const int TIMESPAN_MEAN_INV_SECONDS = 5;
    const int TIMESPAN_MEAN_FEEFILTER_SECONDS = 60;

    internal BlockchainBToken BlockchainBToken;

    internal long PriceLast;
    internal long PriceNext;
    internal int HeightPriceNext;
    internal byte[] IDAccountService;
    internal long ValueCharged;
    internal bool IsPriceAsked;
    internal ModuleOutbound.OfferNewcomer OfferAsked;
    internal bool IsPaymentInBlock;

    internal byte[] Challenge;
    internal byte[] IDAccountPaying;
    internal bool IsPaying;

    internal byte[] HashBlockAnnounced;
    internal DateTime TimeBlockAnnounced;

    internal Inventory InventoryRequested;
    internal int IndexPartRequested;
    internal int CountBytesPartRequested;

    HashSet<byte[]> HashesTXAnnounced = new(new EqualityComparerByteArray());
    internal Dictionary<byte[], DateTime> HashesTXRequested = new(new EqualityComparerByteArray());

    internal HashSet<byte[]> HashesTXQueued = new(new EqualityComparerByteArray());
    internal DateTime TimeInvNext;
    internal DOSMonitor ThrottleTXAnnouncedToPeer = new(
      TXMessage.MAX_LEVEL_ANNOUNCED,
      TXMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES);

    internal double FeeFilterReceived;
    internal double? FeePerByteBlockNextReceived;
    (double FeeFilter, double FeePerByteBlockNext)? FeesSent;
    DateTime TimeFeeFilterNext;

    internal (uint Start, uint End) RangeTXReceived = RangeTXMessage.RANGE_WHOLE;
    internal (uint Start, uint End) RangeTXSent = RangeTXMessage.RANGE_WHOLE;
    int SlotOutbound = -1;

    internal HashSet<byte[]> IDsAccountReceived;
    internal HashSet<byte[]> IDsAccountSent;


    internal PeerBToken(
      NetworkBToken network,
      ISocketCommunication socketCommunication,
      ConnectionType connection)
      : base(network, socketCommunication, connection)
    {
      BlockchainBToken = network.BlockchainBToken;

      MessagesByCommand.Add(VersionMessage.Command, new VersionMessageBToken());
      MessagesByCommand.Add(PriceMessage.Command, new PriceMessage());
      MessagesByCommand.Add(AccountMessage.Command, new AccountMessage());
      MessagesByCommand.Add(SlotRequestMessage.Command, new SlotRequestMessage());
      MessagesByCommand.Add(PartMessage.Command, new PartMessage());
      MessagesByCommand.Add(GetPartMessage.Command, new GetPartMessage());
      MessagesByCommand.Add(SlotWaitMessage.Command, new SlotWaitMessage());
      MessagesByCommand.Add(TXMessage.Command, new TXMessageBToken());
      MessagesByCommand.Add(FeeFilterMessage.Command, new FeeFilterMessage());
      MessagesByCommand.Add(RangeTXMessage.Command, new RangeTXMessage());
      MessagesByCommand.Add(AccountsMessage.Command, new AccountsMessage());
      MessagesByCommand.Add(HeadersMessage.Command, new HeadersMessageBToken());
      MessagesByCommand.Add(InvMessage.Command, new InvMessageBToken());
      MessagesByCommand.Add(VerAckMessage.Command, new VerAckMessageBToken());
      MessagesByCommand.Add(NotFoundMessage.Command, new NotFoundMessageBToken());
      MessagesByCommand.Add(GetDataMessage.Command, new GetDataMessageBToken());
      MessagesByCommand.Add(BlockMessage.Command, new BlockMessageBToken());
    }

    internal long GetPrice(int height)
    {
      return height < HeightPriceNext ? PriceLast : PriceNext;
    }

    protected override bool IsMessageAllowed(NetworkMessage message)
    {
      return Connection == ConnectionType.OUTBOUND
        || StateCurrent != StateProtocol.Handshake
        || message is VersionMessage or VerAckMessage or GetAddrMessage or TXMessage or SlotRequestMessage or AccountMessage;
    }

    internal bool IsPartRequested()
    {
      return StateCurrent is StateProtocol.AccountsDownload or StateProtocol.BlockDownload or StateProtocol.BlocksCompactDownload;
    }

    internal bool CanDeliverBlock(BlockchainBToken.ItemWanted itemWanted)
    {
      bool isAnnouncedByPeer = itemWanted.Header.Hash.IsAllBytesEqual(HashBlockAnnounced);
      bool hasBlockHadTimeToSpread = !itemWanted.IsParentNewest;

      return base.CanDeliverBlock(itemWanted.Header) && (isAnnouncedByPeer || hasBlockHadTimeToSpread && Connection == ConnectionType.OUTBOUND);
    }

    internal async Task RequestTXs(List<byte[]> hashesTXAnnounced)
    {
      NetworkBToken networkBToken = (NetworkBToken)Network;
      List<byte[]> hashesTXToRequest = new();

      lock (networkBToken.LOCK_DownloadsTX)
      {
        foreach (byte[] hashTX in hashesTXAnnounced)
        {
          if (!networkBToken.DownloadsTX.TryGetValue(hashTX, out DownloadTX downloadTX))
          {
            downloadTX = new();
            networkBToken.DownloadsTX.Add(hashTX, downloadTX);
          }

          if (!downloadTX.Announcers.Any(a => a.Peer == this))
          {
            downloadTX.Announcers.Add((this, DateTime.UtcNow));
            HashesTXAnnounced.Add(hashTX);
          }
        }

        foreach (byte[] hashTX in HashesTXAnnounced)
          if (!networkBToken.DownloadsTX.TryGetValue(hashTX, out DownloadTX downloadTX))
            HashesTXAnnounced.Remove(hashTX);
          else if (downloadTX.TryRequestFrom(this))
          {
            HashesTXAnnounced.Remove(hashTX);
            hashesTXToRequest.Add(hashTX);
          }
      }

      if (hashesTXToRequest.Count == 0)
        return;

      lock (HashesTXRequested)
        foreach (byte[] hashTX in hashesTXToRequest)
          HashesTXRequested.TryAdd(hashTX, DateTime.UtcNow);

      await NetworkMessage.SendInventories(
        this,
        GetDataMessage.Command,
        hashesTXToRequest.Select(h => new Inventory(Inventory.InventoryType.MSG_TX, h)).ToList());
    }

    protected override async Task RelayTXs()
    {
      lock (HashesTXRequested)
        if (HashesTXRequested.Values.Any(t => DateTime.UtcNow - t > TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS)))
          throw new ProtocolException($"Peer did not answer a TX request within {TIMEOUT_REQUEST_SECONDS} seconds.");

      await RequestTXs(new());

      if (DateTime.UtcNow >= TimeFeeFilterNext)
      {
        (double FeeFilter, double FeePerByteBlockNext) fees = await BlockchainBToken.RunLocked(() =>
          (BlockchainBToken.GetFeePerByteMin(), BlockchainBToken.GetFeePerByteBlockNext()));

        if (fees != FeesSent)
        {
          await FeeFilterMessage.SendFeeFilter(this, fees.FeeFilter, fees.FeePerByteBlockNext);
          FeesSent = fees;
        }

        TimeFeeFilterNext = DateTime.UtcNow.AddSeconds(
          -TIMESPAN_MEAN_FEEFILTER_SECONDS * Math.Log(1 - Random.Shared.NextDouble()));
      }

      NetworkBToken networkBToken = (NetworkBToken)Network;

      if (networkBToken.Inbound == null)
      {
        int countParts = Network.ConfigurationNetwork.CountMaxOutboundConnections;
        int countPartsCovered = 0;

        lock (networkBToken.LOCK_Peers)
          if (networkBToken.Peers.Contains(this))
          {
            List<int> slotsOccupied = networkBToken.Peers
              .OfType<PeerBToken>()
              .Where(p => p != this && p.SlotOutbound >= 0)
              .Select(p => p.SlotOutbound)
              .ToList();

            if (SlotOutbound < 0)
              SlotOutbound = Enumerable.Range(0, countParts).First(s => !slotsOccupied.Contains(s));

            int distanceSlotNext = Enumerable.Range(1, countParts)
              .First(d => d == countParts || slotsOccupied.Contains((SlotOutbound + d) % countParts));

            countPartsCovered = Math.Min(distanceSlotNext + 1, countParts);
          }

        if (countPartsCovered > 0)
        {
          (bool isMining, List<byte[]> iDsAccount) = await BlockchainBToken.RunLocked(() =>
            (BlockchainBToken.MinerBToken.IsMining(), BlockchainBToken.MinerBToken.IDsAccountCoinbase.ToList()));

          (uint Start, uint End) range = (
            (uint)(((ulong)SlotOutbound << 32) / (ulong)countParts),
            (uint)(((ulong)(SlotOutbound + countPartsCovered) << 32) / (ulong)countParts - 1));

          double shareTX = 0;

          if (isMining && (range != RangeTXSent || IDsAccountSent != null))
          {
            await RangeTXMessage.SendRangeTX(this, range);
            RangeTXSent = range;
            IDsAccountSent = null;

            shareTX = ((uint)(range.End - range.Start) + 1.0) / (1UL << 32);
          }
          else if (!isMining && (IDsAccountSent == null || !IDsAccountSent.SetEquals(iDsAccount)))
          {
            await NetworkMessage.SendItems(this, AccountsMessage.Command, iDsAccount);
            RangeTXSent = RangeTXMessage.RANGE_WHOLE;
            IDsAccountSent = new(iDsAccount, new EqualityComparerByteArray());

            shareTX = 1.0 / countParts;
          }

          if (shareTX > 0)
            MessagesByCommand[TXMessage.Command].DOSMonitor.SetLimits(
              (int)(TXMessage.MAX_LEVEL_DOS * shareTX),
              (int)(TXMessage.AMOUNT_DRAIN_DOS_PER_10_MINUTES * shareTX));
        }
      }

      if (DateTime.UtcNow < TimeInvNext)
        return;

      HashSet<byte[]> hashesQueued;

      lock (HashesTXQueued)
        hashesQueued = new(HashesTXQueued, new EqualityComparerByteArray());

      List<byte[]> hashesTX = new();

      if (hashesQueued.Count > 0)
      {
        List<BlockchainBToken.TXBToken> tXsRanked = await BlockchainBToken.RunLocked(() => BlockchainBToken.GetTXsRanked(hashesQueued));

        HashSet<byte[]> iDsAccountSkipped = new(new EqualityComparerByteArray());
        int indexStop = 0;

        for (; indexStop < tXsRanked.Count; indexStop++)
        {
          BlockchainBToken.TXBToken tX = tXsRanked[indexStop];

          if (iDsAccountSkipped.Contains(tX.IDAccountSource) || tX.GetFeePerByte() < FeeFilterReceived)
            iDsAccountSkipped.Add(tX.IDAccountSource);
          else if (hashesTX.Count == InvMessage.COUNT_MAX_INVENTORIES || !ThrottleTXAnnouncedToPeer.TryIncrement(tX.CountBytes))
            break;
          else
            hashesTX.Add(tX.Hash);
        }

        hashesQueued.ExceptWith(tXsRanked
          .Skip(indexStop)
          .Where(t => !iDsAccountSkipped.Contains(t.IDAccountSource))
          .Select(t => t.Hash));

        lock (HashesTXQueued)
          HashesTXQueued.ExceptWith(hashesQueued);
      }

      if (hashesTX.Count > 0)
      {
        await NetworkMessage.SendInventories(
          this,
          InvMessage.Command,
          hashesTX.Select(h => new Inventory(Inventory.InventoryType.MSG_TX, h)).ToList());

        TimeInvNext = DateTime.UtcNow.AddSeconds(
          -TIMESPAN_MEAN_INV_SECONDS * Math.Log(1 - Random.Shared.NextDouble()));
      }
    }
  }
}
