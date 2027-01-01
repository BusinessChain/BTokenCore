namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleOutbound
  {
    internal class OfferNewcomer
    {
      internal byte[] IDAccountService;
      internal string IP;
      internal long Price;
      internal int Nonce;
      internal int HeightAccountCreated;
      internal double FeePerByte;
      internal byte[] TXPayment;
      internal byte[] HashTX;
      internal bool IsSent;


      internal long GetAmount()
      {
        return COUNT_BLOCKS_PREPAID_MIN * Price;
      }
    }

    const int COUNT_BLOCKS_ATTEMPT_NEWCOMER = 6;

    List<OfferNewcomer> Offers = new();
    int CountProvidersNewcomer;
    int HeightPaymentsNewcomer;
    bool IsSynced;
    Dictionary<string, int> HeightsOfferAskedByIP = new();


    bool IsParentSynced()
    {
      Blockchain blockchainParent = Network.BlockchainBToken.BlockchainParent;

      return Network.NetworkParent.IsPeerConnected() && blockchainParent.IsBlockTipAtHeaderTip() && blockchainParent.IsTipRecent();
    }

    bool TrySync()
    {
      IsSynced &= Network.BlockchainBToken.BlockchainParent.IsTipRecent();

      if (IsSynced || !Network.NetworkParent.IsPeerConnected() || !Network.BlockchainBToken.IsSynced())
        return IsSynced;

      IsSynced = true;
      PassPaymentsNewcomer();

      return true;
    }

    void DropOffers()
    {
      Offers = new();
      HeightPaymentsNewcomer = 0;
    }

    void PassPaymentsNewcomer()
    {
      List<OfferNewcomer> offers = Offers.Any(o => o.IsSent) ? Offers : [];

      DropOffers();

      foreach (OfferNewcomer offer in offers)
        try
        {
          Network.SendTX(offer.TXPayment);
        }
        catch (ProtocolException)
        { }
    }

    string ChooseIPNewcomer(List<string> iPs, int height)
    {
      if (!IsParentSynced())
        return iPs.FirstOrDefault();

      List<PeerBToken> peersOutbound;

      lock (Network.LOCK_Peers)
        peersOutbound = Network.Peers.Where(p => p.Connection == Peer.ConnectionType.OUTBOUND).Cast<PeerBToken>().ToList();

      if (HeightPaymentsNewcomer > 0)
      {
        if (height < HeightPaymentsNewcomer + COUNT_BLOCKS_ATTEMPT_NEWCOMER || peersOutbound.Any(p => p.IDAccountService != null))
          return Offers.Select(o => o.IP).FirstOrDefault(iPs.Contains) ?? iPs.FirstOrDefault();

        DropOffers();
        CountProvidersNewcomer = Math.Max(1, CountProvidersNewcomer / 2);
      }

      if (iPs.Find(i => GetRank(i, PricesByIP.TryGetValue(i, out (long price, int height) known) ? known.price : 1) == 0) is string iPCredited)
        return iPCredited;

      foreach (string iPOutdated in HeightsOfferAskedByIP.Where(h => height >= h.Value + COUNT_BLOCKS_ATTEMPT_NEWCOMER).Select(h => h.Key).ToList())
        HeightsOfferAskedByIP.Remove(iPOutdated);

      int countConnectionsFree = Network.ConfigurationNetwork.CountMaxOutboundConnections - peersOutbound.Count;

      if (Offers.Count < Math.Min(CountProvidersNewcomer, countConnectionsFree))
      {
        string iPUnknown = iPs.Find(i => !HeightsOfferAskedByIP.ContainsKey(i));

        if (iPUnknown != null)
        {
          HeightsOfferAskedByIP.Add(iPUnknown, height);
          IPsPriceAsked.Add(iPUnknown);
        }

        if (iPUnknown != null || IPsPriceAsked.Count > 0)
          return iPUnknown;
      }

      return TryCreatePayments(height)
        ? Offers.Select(o => o.IP).FirstOrDefault(iPs.Contains) ?? iPs.FirstOrDefault()
        : iPs.FirstOrDefault();
    }

    (bool isSlotRequested, List<byte[]> tXsPayment, byte[] proof) AnswerPriceNewcomer(PeerBToken peer, byte[] iDAccountService, bool isSlotAvailable, byte[] challenge, long price)
    {
      string iP = peer.GetIP();

      OfferNewcomer offer = HeightPaymentsNewcomer > 0
        ? Offers.Find(o => o.IP == iP && o.IDAccountService.IsAllBytesEqual(iDAccountService))
        : null;

      bool isCredited = Network.ProvidersOutboundStored.FindById(iDAccountService) is LiteDB.BsonDocument provider
        && provider[NAME_FIELD_IP].AsString == iP
        && provider[NAME_FIELD_CREDIT].AsInt64 >= price;

      if (offer != null || isCredited)
      {
        peer.IDAccountService = iDAccountService;
        peer.IsPaymentInBlock = isSlotAvailable && isCredited;

        if (offer == null)
          return (true, [], CreateProof(challenge, iDAccountService));

        offer.IsSent = true;

        return (true, [offer.TXPayment], CreateProof(challenge, iDAccountService));
      }

      if (!peer.IsPriceAsked)
        return (true, [], null);

      if (isSlotAvailable && IsAffordable(price))
        peer.OfferAsked = new() { IDAccountService = iDAccountService, IP = iP, Price = price };

      return (false, [], null);
    }

    internal void AddOffer(OfferNewcomer offer)
    {
      if (HeightPaymentsNewcomer > 0
        || offer.HeightAccountCreated <= 0
        || offer.Nonce < 0
        || !(offer.FeePerByte >= 0)
        || Offers.Any(o => o.IDAccountService.IsAllBytesEqual(offer.IDAccountService))
        || Network.ProvidersOutboundStored.FindById(offer.IDAccountService) is LiteDB.BsonDocument provider && provider[NAME_FIELD_IP].AsString != offer.IP)
        return;

      Offers.Add(offer);
    }

    bool TryCreatePayments(int height)
    {
      if (Offers.Count == 0)
        return false;

      long value = Offers.Sum(o => o.GetAmount());
      long feeMax = Budget / Network.ConfigurationNetwork.CountMaxOutboundConnections - value;
      int countBytes = LENGTH_TX_WITHOUT_OUTPUTS + Offers.Count * LENGTH_OUTPUT;

      foreach (OfferNewcomer offer in Offers)
      {
        BlockchainBToken.TXBToken tX = new()
        {
          KeyPublic = WalletPaying.GetKeyPublic(IDAccountPaying),
          HeightAccountCreated = offer.HeightAccountCreated,
          Nonce = offer.Nonce,
          Fee = (long)Math.Min(feeMax, Math.Ceiling(countBytes * offer.FeePerByte))
        };

        tX.TXOutputs.AddRange(Offers.Select(o => new TXOutputP2PKH(o.GetAmount(), o.IDAccountService)));
        tX.Serialize(WalletPaying, Network.BlockchainBToken.IDToken);

        offer.TXPayment = tX.TXRaw;
        offer.HashTX = tX.Hash;
      }

      long valueMax = Offers.DistinctBy(o => (o.Nonce, o.HeightAccountCreated)).Count() * (value + feeMax);

      PaymentsUnproven.RemoveAll(p => height >= p.height + COUNT_BLOCKS_PER_DAY);

      if (PaymentsUnproven.Sum(p => p.value) + valueMax > Budget)
      {
        ReasonPaymentFailed = "The budget of the day is used up.";
        DropOffers();
        return false;
      }

      PaymentsUnproven.Add((height, valueMax));

      foreach (OfferNewcomer offer in Offers)
        Network.ProvidersOutboundStored.Upsert(LoadProvider(offer.IDAccountService, offer.IP, height));

      HeightPaymentsNewcomer = height;

      return true;
    }
  }
}
