using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleOutbound
  {
    const int COUNT_CONNECTIONS_RANDOM = 2;
    const int COUNT_BLOCKS_PER_DAY = 144;
    const int COUNT_BLOCKS_PREPAID_MIN = 6;
    const int COUNT_BLOCKS_PREPAID_MAX = 7 * COUNT_BLOCKS_PER_DAY;
    const int COUNT_BLOCKS_REFILL = 3;
    const int COUNT_BLOCKS_IP_CHANGE = 24;
    const int COUNT_BLOCKS_PRICE_KNOWN = 24;
    const int COUNT_MAX_REFUSALS = 3;
    const int LENGTH_TX_WITHOUT_OUTPUTS = Crypto.LENGTH_KEY_PUBLIC_COMPRESSED + 2 * sizeof(int) + sizeof(long) + 1 + sizeof(int) + 1 + Crypto.LENGTH_SIGNATURE_MAX;
    const int LENGTH_OUTPUT = sizeof(long) + 1 + TXOutputP2PKH.LENGTH_SCRIPT_P2PKH;

    const string ID_PAYING = "paying";
    const string NAME_FIELD_BUDGET = "budget";
    const string NAME_FIELD_ID_ACCOUNT = "iDAccount";
    const string ID_IPS_AVOIDED = "iPsAvoided";
    const string NAME_FIELD_IPS = "iPs";
    const string NAME_FIELD_IP = "iP";
    const string NAME_FIELD_CREDIT = "credit";
    const string NAME_FIELD_PREPAID = "prepaid";
    const string NAME_FIELD_EARNED = "earned";
    const string NAME_FIELD_HEIGHT_CHARGED = "heightCharged";
    const string NAME_FIELD_HEIGHT_SERVED = "heightServed";
    const string NAME_FIELD_COUNT_REFUSALS = "countRefusals";

    NetworkBToken Network;

    long Budget;
    internal byte[] IDAccountPaying;
    Wallet WalletPaying;
    string ReasonPaymentFailed;

    Dictionary<string, (long price, int height)> PricesByIP = new();
    List<(int height, long value)> PaymentsUnproven = new();
    HashSet<string> IPsPriceAsked = new();
    HashSet<string> IPsRandom = new();
    HashSet<string> IPsAvoided = new();

    byte[] HashBlockInsertedLast;
    DateTime TimeBlockInsertedLast;


    internal ModuleOutbound(NetworkBToken network)
    {
      Network = network;
      CountProvidersNewcomer = network.ConfigurationNetwork.CountMaxOutboundConnections;

      if (network.SettingsStored.FindById(ID_PAYING) is BsonDocument settingsPaying)
      {
        Budget = settingsPaying[NAME_FIELD_BUDGET].AsInt64;
        IDAccountPaying = settingsPaying[NAME_FIELD_ID_ACCOUNT].AsBinary;
      }

      if (network.SettingsStored.FindById(ID_IPS_AVOIDED) is BsonDocument iPsAvoided)
        IPsAvoided.UnionWith(iPsAvoided[NAME_FIELD_IPS].AsArray.Select(iP => iP.AsString));

      network.IPAddresses.UnionWith(network.ProvidersOutboundStored.FindAll().Select(p => p[NAME_FIELD_IP].AsString));

      network.BlockchainBToken.OnBlockInsertedInTransaction += block => ChangePayments(block, 1);
      network.BlockchainBToken.OnBlockRolledBackInTransaction += block => ChangePayments(block, -1);
      network.BlockchainBToken.OnBlockInserted += block =>
      {
        HashBlockInsertedLast = block.Header.Hash;
        TimeBlockInsertedLast = DateTime.UtcNow;
        TrySync();
      };
      network.BlockchainBToken.BlockchainParent.OnBlockInserted += block =>
      {
        if (block.Header.HeaderNext == null)
          JudgeProviders(block.Header.Height);
      };
    }

    internal void StartPaying(long budget, byte[] iDAccount, Wallet wallet)
    {
      if (budget <= 0)
        throw new ProtocolException($"Budget {budget} must be above zero.", "budget");

      if (!wallet.IsKeyOwned(iDAccount))
        throw new ProtocolException($"The key of the address {iDAccount.BinaryToBase58Check()} is missing.", "keysPrivate");

      if (!iDAccount.IsAllBytesEqual(IDAccountPaying))
      {
        foreach (BsonDocument provider in Network.ProvidersOutboundStored.FindAll().ToList())
        {
          provider[NAME_FIELD_CREDIT] = 0L;
          provider[NAME_FIELD_PREPAID] = 0L;
          Network.ProvidersOutboundStored.Update(provider);
        }

        lock (Network.LOCK_Peers)
          foreach (PeerBToken peer in Network.Peers)
            peer.IDAccountService = null;

        DropOffers();
      }

      Budget = budget;
      IDAccountPaying = iDAccount;
      WalletPaying = wallet;
      ReasonPaymentFailed = null;

      Network.SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_PAYING,
        [NAME_FIELD_BUDGET] = Budget,
        [NAME_FIELD_ID_ACCOUNT] = IDAccountPaying
      });
    }

    internal void StopPaying()
    {
      WalletPaying = null;
    }

    bool IsAffordable(long price)
    {
      return price <= Budget / Network.ConfigurationNetwork.CountMaxOutboundConnections / COUNT_BLOCKS_PER_DAY;
    }

    void ChangePayments(Block block, int sign)
    {
      if (IDAccountPaying == null)
        return;

      foreach (BlockchainBToken.TXBToken tX in block.TXs.Skip(1).Cast<BlockchainBToken.TXBToken>().Where(t => t.IDAccountSource.IsAllBytesEqual(IDAccountPaying)))
      {
        if (sign > 0 && HeightPaymentsNewcomer > 0 && Offers.Any(o => tX.Hash.IsAllBytesEqual(o.HashTX)))
          DropOffers();

        foreach (TXOutputP2PKH tXOutput in tX.TXOutputs.OfType<TXOutputP2PKH>())
          if (Network.ProvidersOutboundStored.FindById(tXOutput.IDAccount) is BsonDocument provider)
          {
            provider[NAME_FIELD_CREDIT] = provider[NAME_FIELD_CREDIT].AsInt64 + sign * tXOutput.Value;
            provider[NAME_FIELD_PREPAID] = provider[NAME_FIELD_PREPAID].AsInt64 + sign * tXOutput.Value;
            Network.ProvidersOutboundStored.Update(provider);
          }
      }
    }

    internal string ChooseIP(List<string> iPsCandidate)
    {
      List<string> iPs = iPsCandidate.Except(IPsAvoided).OrderBy(i => Random.Shared.Next()).ToList();

      if (WalletPaying == null)
        return iPs.FirstOrDefault();

      lock (Network.LOCK_Peers)
        IPsRandom.IntersectWith(Network.Peers
          .Where(p => p.Connection == Peer.ConnectionType.OUTBOUND)
          .Select(p => p.GetIP())
          .Concat(Network.IPsHandshakeOutbound)
          .ToList());

      int height = Network.BlockchainBToken.BlockchainParent.GetHeight();

      foreach (string iPOutdated in PricesByIP.Where(p => height >= p.Value.height + COUNT_BLOCKS_PRICE_KNOWN).Select(p => p.Key).ToList())
        PricesByIP.Remove(iPOutdated);

      iPs.RemoveAll(i => PricesByIP.TryGetValue(i, out (long price, int height) known) && !IsAffordable(known.price));

      if (!TrySync())
        return ChooseIPNewcomer(iPs, height);

      if (iPs.Count > 0 && IPsRandom.Count < COUNT_CONNECTIONS_RANDOM)
      {
        IPsRandom.Add(iPs[0]);
        return iPs[0];
      }

      List<(string iP, long price, int rank)> providers = iPs
        .Where(PricesByIP.ContainsKey)
        .Select(i => (i, PricesByIP[i].price, GetRank(i, PricesByIP[i].price)))
        .ToList();

      string iPUnknown = iPs.Find(i => !PricesByIP.ContainsKey(i) && !IPsPriceAsked.Contains(i));

      if (iPUnknown != null
        && (providers.Count == 0 || PricesByIP.Keys.Union(IPsPriceAsked).Count() < 2 * Network.ConfigurationNetwork.CountMaxOutboundConnections))
      {
        IPsPriceAsked.Add(iPUnknown);
        return iPUnknown;
      }

      return providers.OrderBy(p => p.rank).ThenBy(p => p.price).FirstOrDefault().iP;
    }

    int GetRank(string iP, long price)
    {
      List<BsonDocument> providers = Network.ProvidersOutboundStored.Find(Query.EQ(NAME_FIELD_IP, iP)).ToList();

      if (providers.Any(p => p[NAME_FIELD_CREDIT].AsInt64 >= price && price > 0))
        return 0;

      return providers.Any(p => p[NAME_FIELD_EARNED].AsInt64 > 0) ? 1 : 2;
    }

    internal (bool isSlotRequested, List<byte[]> tXsPayment, byte[] proof) AnswerPrice(PeerBToken peer, byte[] iDAccountService, bool isSlotAvailable, byte[] challenge)
    {
      int height = Network.BlockchainBToken.BlockchainParent.GetHeight();
      string iP = peer.GetIP();
      long price = peer.GetPrice(height);

      PricesByIP[iP] = (price, height);
      peer.IsPriceAsked = price > 0 && IPsPriceAsked.Contains(iP);

      if (WalletPaying == null || price == 0)
        return (true, [], null);

      if (!TrySync())
        return AnswerPriceNewcomer(peer, iDAccountService, isSlotAvailable, challenge, price);

      if (Network.BlockchainBToken.GetValuePaidPending(IDAccountPaying, iDAccountService) is not long valuePending)
        return (true, [], null);

      if (peer.IsPriceAsked || !IsAffordable(price))
        return (false, [], null);

      BsonDocument provider = LoadProvider(iDAccountService, iP, height);

      if (provider[NAME_FIELD_IP].AsString != iP)
      {
        if (height < provider[NAME_FIELD_HEIGHT_SERVED].AsInt32 + COUNT_BLOCKS_IP_CHANGE)
          return (false, [], null);

        provider[NAME_FIELD_IP] = iP;
        provider[NAME_FIELD_EARNED] = 0L;
        provider[NAME_FIELD_HEIGHT_SERVED] = height;
      }

      if (height >= provider[NAME_FIELD_HEIGHT_CHARGED].AsInt32 + COUNT_BLOCKS_PREPAID_MAX)
        provider[NAME_FIELD_PREPAID] = Math.Max(0, provider[NAME_FIELD_CREDIT].AsInt64);

      Network.ProvidersOutboundStored.Upsert(provider);

      if (provider[NAME_FIELD_CREDIT].AsInt64 + valuePending < price)
      {
        long fee = GetFee(1);
        long amount = GetAllowance(provider, price, fee) - provider[NAME_FIELD_PREPAID].AsInt64 - valuePending;
        long amountMissing = price - provider[NAME_FIELD_CREDIT].AsInt64 - valuePending;
        bool isUnproven = provider[NAME_FIELD_EARNED].AsInt64 == 0;

        PaymentsUnproven.RemoveAll(p => height >= p.height + COUNT_BLOCKS_PER_DAY);

        if (!isSlotAvailable
          || amount < amountMissing
          || isUnproven && PaymentsUnproven.Sum(p => p.value) + amount + fee > Budget)
          return (false, [], null);

        amount = Math.Min(amount, GetPaymentMax(amountMissing, fee, GetBalanceAvailable(fee)));

        if (amount < amountMissing)
        {
          ReasonPaymentFailed = $"The balance of the address {IDAccountPaying.BinaryToBase58Check()} does not cover the price.";
          return (true, [], null);
        }

        if (!TryPay([new TXOutputP2PKH(amount, iDAccountService)], fee))
          return (true, [], null);

        if (isUnproven)
          PaymentsUnproven.Add((height, amount + fee));
      }

      peer.IDAccountService = iDAccountService;
      peer.IsPaymentInBlock = isSlotAvailable && provider[NAME_FIELD_CREDIT].AsInt64 >= price;

      List<byte[]> tXsPayment = provider[NAME_FIELD_CREDIT].AsInt64 < price
        ? Network.BlockchainBToken.GetTXsPending(IDAccountPaying).Select(t => t.TXRaw).ToList()
        : [];

      return (true, tXsPayment, CreateProof(challenge, iDAccountService));
    }

    BsonDocument LoadProvider(byte[] iDAccountService, string iP, int height)
    {
      return Network.ProvidersOutboundStored.FindById(iDAccountService) ?? new BsonDocument
      {
        ["_id"] = iDAccountService,
        [NAME_FIELD_IP] = iP,
        [NAME_FIELD_CREDIT] = 0L,
        [NAME_FIELD_PREPAID] = 0L,
        [NAME_FIELD_EARNED] = 0L,
        [NAME_FIELD_HEIGHT_CHARGED] = height - 1,
        [NAME_FIELD_HEIGHT_SERVED] = height,
        [NAME_FIELD_COUNT_REFUSALS] = 0
      };
    }

    byte[] CreateProof(byte[] challenge, byte[] iDAccountService)
    {
      byte[] message = SlotRequestMessage.CreateMessageProof(Network.BlockchainBToken.IDToken, challenge, iDAccountService);

      return [.. WalletPaying.GetKeyPublic(IDAccountPaying), .. WalletPaying.GetSignature(IDAccountPaying, message)];
    }

    long GetFee(int countOutputs)
    {
      return (long)Math.Ceiling((LENGTH_TX_WITHOUT_OUTPUTS + countOutputs * LENGTH_OUTPUT) * Network.BlockchainBToken.GetFeePerByteBlockNext());
    }

    long GetBalanceAvailable(long fee)
    {
      return Network.BlockchainBToken.GetAccountPending(IDAccountPaying).Balance - fee - 1;
    }

    long GetPaymentMax(long amountMin, long fee, long balanceAvailable)
    {
      return Math.Min(balanceAvailable, Math.Max(Math.Max(amountMin, fee), balanceAvailable / Network.ConfigurationNetwork.CountMaxOutboundConnections));
    }

    static long GetAllowance(BsonDocument provider, long price, long fee)
    {
      long allowance = Math.Min(COUNT_BLOCKS_PREPAID_MAX * price, Math.Max(COUNT_BLOCKS_PREPAID_MIN * price, provider[NAME_FIELD_EARNED].AsInt64));

      return Math.Max(fee, allowance);
    }

    bool TryPay(List<TXOutput> tXOutputs, long fee)
    {
      try
      {
        BlockchainBToken.TXBToken tX = Network.BlockchainBToken.CreateTXBTokenUnsigned(WalletPaying.GetKeyPublic(IDAccountPaying), fee, tXOutputs);

        tX.Serialize(WalletPaying, Network.BlockchainBToken.IDToken);
        Network.SendTX(tX.TXRaw);

        ReasonPaymentFailed = null;
        return true;
      }
      catch (ProtocolException exception)
      {
        ReasonPaymentFailed = exception.Message;
        return false;
      }
    }

    internal void HandleAdmitted(PeerBToken peer)
    {
      IPsPriceAsked.Remove(peer.GetIP());

      if (peer.IDAccountService == null)
        return;

      int height = Network.BlockchainBToken.BlockchainParent.GetHeight();
      BsonDocument provider = Network.ProvidersOutboundStored.FindById(peer.IDAccountService);

      provider[NAME_FIELD_COUNT_REFUSALS] = 0;
      Network.ProvidersOutboundStored.Update(provider);

      CountProvidersNewcomer = Network.ConfigurationNetwork.CountMaxOutboundConnections;

      if (provider[NAME_FIELD_HEIGHT_CHARGED].AsInt32 < height)
        Charge(peer, provider, peer.GetPrice(height), height);
    }

    void Charge(PeerBToken peer, BsonDocument provider, long price, int height)
    {
      peer.ValueCharged = price;
      provider[NAME_FIELD_CREDIT] = provider[NAME_FIELD_CREDIT].AsInt64 - price;
      provider[NAME_FIELD_HEIGHT_CHARGED] = height;
      ChangeEarned(provider, price);
    }

    void ChangeEarned(BsonDocument provider, long value)
    {
      provider[NAME_FIELD_PREPAID] = provider[NAME_FIELD_PREPAID].AsInt64 - value;
      provider[NAME_FIELD_EARNED] = provider[NAME_FIELD_EARNED].AsInt64 + value;
      Network.ProvidersOutboundStored.Update(provider);
    }

    internal void HandleDisconnected(PeerBToken peer)
    {
      if (peer.IDAccountService == null)
        return;

      BsonDocument provider = Network.ProvidersOutboundStored.FindById(peer.IDAccountService);

      ChangeEarned(provider, -peer.ValueCharged);
    }

    internal bool IsProviderKnown(string iP)
    {
      return Network.ProvidersOutboundStored.Exists(Query.EQ(NAME_FIELD_IP, iP));
    }

    internal void HandleFailed(string iP, PeerBToken peer, bool isPriceReceived)
    {
      IPsPriceAsked.Remove(iP);

      if (!isPriceReceived)
      {
        PricesByIP.Remove(iP);
        return;
      }

      if (!peer.IsPaymentInBlock || peer.IDAccountService == null)
        return;

      BsonDocument provider = Network.ProvidersOutboundStored.FindById(peer.IDAccountService);

      provider[NAME_FIELD_COUNT_REFUSALS] = provider[NAME_FIELD_COUNT_REFUSALS].AsInt32 + 1;

      if (provider[NAME_FIELD_COUNT_REFUSALS].AsInt32 >= COUNT_MAX_REFUSALS)
      {
        provider[NAME_FIELD_CREDIT] = 0L;

        if (provider[NAME_FIELD_EARNED].AsInt64 == 0)
          AvoidIP(iP);
      }

      Network.ProvidersOutboundStored.Update(provider);
    }

    void AvoidIP(string iP)
    {
      IPsAvoided.Add(iP);

      Network.SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_IPS_AVOIDED,
        [NAME_FIELD_IPS] = new BsonArray(IPsAvoided.Select(i => new BsonValue(i)))
      });
    }

    void JudgeProviders(int height)
    {
      List<PeerBToken> peersOutbound;

      lock (Network.LOCK_Peers)
        peersOutbound = Network.Peers.Where(p => p.Connection == Peer.ConnectionType.OUTBOUND).Cast<PeerBToken>().ToList();

      List<(PeerBToken peer, BsonDocument provider, long valuePending)> providersPaid = new();
      bool isRefillDue = false;
      bool isAccountMissing = !TrySync() || IDAccountPaying == null || Network.BlockchainBToken.GetAccount(IDAccountPaying) == null;

      foreach (PeerBToken peer in peersOutbound.Where(p => p.IDAccountService != null))
      {
        BsonDocument provider = Network.ProvidersOutboundStored.FindById(peer.IDAccountService);

        if (provider[NAME_FIELD_HEIGHT_CHARGED].AsInt32 >= height)
          continue;

        if (IsServed(peer, peersOutbound))
        {
          provider[NAME_FIELD_HEIGHT_SERVED] = height;
          Network.ProvidersOutboundStored.Update(provider);
        }
        else
          ChangeEarned(provider, -peer.ValueCharged);

        peer.ValueCharged = 0;

        long price = peer.GetPrice(height);
        long valuePending = HeightPaymentsNewcomer > 0
          ? Offers.Where(o => o.IDAccountService.IsAllBytesEqual(peer.IDAccountService)).Sum(o => o.GetAmount())
          : Network.BlockchainBToken.GetValuePaidPending(IDAccountPaying, peer.IDAccountService) ?? 0;
        bool isCredited = provider[NAME_FIELD_CREDIT].AsInt64 + valuePending >= price;

        if (price == 0 || !isCredited && (WalletPaying == null || isAccountMissing))
        {
          peer.IDAccountService = null;
          continue;
        }

        if (!isCredited || WalletPaying != null && !IsAffordable(price))
        {
          if (!isCredited && provider[NAME_FIELD_EARNED].AsInt64 == 0)
            AvoidIP(peer.GetIP());

          peer.IDAccountService = null;
          peer.Dispose();
          continue;
        }

        Charge(peer, provider, price, height);

        isRefillDue |= provider[NAME_FIELD_CREDIT].AsInt64 + valuePending < COUNT_BLOCKS_REFILL * price;
        providersPaid.Add((peer, provider, valuePending));
      }

      if (!isRefillDue || WalletPaying == null || isAccountMissing)
        return;

      long fee = GetFee(providersPaid.Count);
      long balanceAvailable = GetBalanceAvailable(fee);
      long balanceAvailableInitial = balanceAvailable;
      List<TXOutput> tXOutputs = new();

      foreach ((PeerBToken peer, BsonDocument provider, long valuePending) in providersPaid.OrderBy(p => p.provider[NAME_FIELD_CREDIT].AsInt64 + p.valuePending))
      {
        long allowance = GetAllowance(provider, peer.GetPrice(height), fee);
        long valuePrepaid = provider[NAME_FIELD_PREPAID].AsInt64 + valuePending;
        long amount = Math.Min(balanceAvailable, Math.Min(allowance - valuePrepaid, GetPaymentMax(peer.GetPrice(height), fee, balanceAvailableInitial)));

        if (valuePrepaid >= allowance / 2 || amount <= 0 || !Network.BlockchainBToken.CanReceive(peer.IDAccountService))
          continue;

        tXOutputs.Add(new TXOutputP2PKH(amount, peer.IDAccountService));
        balanceAvailable -= amount;
      }

      if (tXOutputs.Count > 0)
        TryPay(tXOutputs, fee);
    }

    bool IsServed(PeerBToken peer, List<PeerBToken> peersOutbound)
    {
      if (HashBlockInsertedLast == null || TimeBlockInsertedLast < peer.TimeConnected)
        return true;

      if (IsBlockAnnounced(peer) && !peer.HashesBlockRefused.ContainsKey(HashBlockInsertedLast))
        return true;

      return !peersOutbound.Any(p => p != peer && IsBlockAnnounced(p));
    }

    bool IsBlockAnnounced(PeerBToken peer)
    {
      return HashBlockInsertedLast.IsAllBytesEqual(peer.HashBlockAnnounced) || peer.TimeBlockAnnounced > TimeBlockInsertedLast;
    }
  }
}
