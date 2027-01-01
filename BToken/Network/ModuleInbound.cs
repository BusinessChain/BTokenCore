using LiteDB;
using System.Security.Cryptography;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  protected partial class ModuleInbound
  {
    const int COUNT_PEERS_PROTECTED_PER_CRITERION = 4;
    const int SECONDS_GRACE_EVICTION = 600;
    const int COUNT_CONNECTIONS_PER_BOX = 250;
    const int COUNT_SLOTS_PER_BOX = 8;
    const int COUNT_MAX_CALLS = 10;
    const int COUNT_CALLS_DRAIN_PER_10_MINUTES = 10;
    const int COUNT_BLOCKS_ANNOUNCEMENT_PRICE = 24;
    const int COUNT_BLOCKS_CREDIT_PENDING = 3;
    const int COUNT_BLOCKS_RENEWAL_CREDIT_PENDING = 1008;
    internal static readonly int SecondsWaitMax = SchedulerSlots.GetSecondsWait(COUNT_CONNECTIONS_PER_BOX - COUNT_SLOTS_PER_BOX, COUNT_SLOTS_PER_BOX);

    const string ID_PRICE = "price";
    const string NAME_FIELD_PRICE_LAST = "priceLast";
    const string NAME_FIELD_PRICE_NEXT = "priceNext";
    const string NAME_FIELD_HEIGHT_PRICE_NEXT = "heightPriceNext";
    const string NAME_FIELD_ID_ACCOUNT_SERVICE = "iDAccountService";
    const string NAME_FIELD_VALUE_PAID = "valuePaid";
    const string NAME_FIELD_VALUE_CHARGED = "valueCharged";
    const string NAME_FIELD_HEIGHT_CHARGED = "heightCharged";

    NetworkBToken Network;

    internal int CountBoxes;
    int CountMaxConnections;

    internal long PriceLast;
    internal long PriceNext;
    internal int HeightPriceNext;
    internal byte[] IDAccountService = new byte[Crypto.LENGTH_HASH160];

    List<Peer> PeersHandshakeInbound = new();
    Dictionary<string, DOSMonitor> MonitorsCallsByIP = new();
    Dictionary<string, (byte[] iDAccount, int height)> CreditsPendingByIP = new();

    internal SchedulerSlots SchedulerSegments;
    internal SchedulerSlots SchedulerBlocks;


    internal ModuleInbound(NetworkBToken network, int countBoxes)
    {
      Network = network;
      CountBoxes = countBoxes;
      CountMaxConnections = countBoxes * COUNT_CONNECTIONS_PER_BOX;

      SchedulerSegments = new(countBoxes * COUNT_SLOTS_PER_BOX);
      SchedulerBlocks = new(countBoxes * COUNT_SLOTS_PER_BOX);

      if (network.SettingsStored.FindById(ID_PRICE) is BsonDocument settingsPrice)
      {
        PriceLast = settingsPrice[NAME_FIELD_PRICE_LAST].AsInt64;
        PriceNext = settingsPrice[NAME_FIELD_PRICE_NEXT].AsInt64;
        HeightPriceNext = settingsPrice[NAME_FIELD_HEIGHT_PRICE_NEXT].AsInt32;
        IDAccountService = settingsPrice[NAME_FIELD_ID_ACCOUNT_SERVICE].AsBinary;
      }

      network.BlockchainBToken.OnBlockRolledBack += SchedulerSegments.DropItemsRolledBack;
      network.BlockchainBToken.OnBlockInsertedInTransaction += block => ChangeValuesPaid(block, 1);
      network.BlockchainBToken.OnBlockRolledBackInTransaction += block => ChangeValuesPaid(block, -1);
      network.BlockchainBToken.OnBlockInserted += block => ChargeCustomers();
      network.BlockchainBToken.BlockchainParent.OnBlockInserted += block =>
      {
        if (block.Header.HeaderNext == null)
          ChargeCustomers();
      };
    }

    internal async Task Start()
    {
      Network.Communication.StartListenerCommunicationInbound(Network.ConfigurationNetwork.Port);

      while (true)
      {
        ISocketCommunication socketCommunication = null;

        try
        {
          socketCommunication = await Network.Communication.AcceptSocketCommunicationInbound();

          string iP = socketCommunication.GetIP();
          Peer peer;

          lock (Network.LOCK_Peers)
          {
            if (!TryCountCall(iP)
              || PeersHandshakeInbound.Count >= CountMaxConnections
              || PeersHandshakeInbound.Any(p => p.GetIP().Equals(iP)))
              throw new ProtocolException("Inbound request rejected.");

            peer = Network.CreatePeer(socketCommunication, Peer.ConnectionType.INBOUND);
            PeersHandshakeInbound.Add(peer);
          }

          StartPeerInbound(peer);
        }
        catch
        {
          socketCommunication?.Dispose();
        }
      }
    }

    bool TryCountCall(string iP)
    {
      foreach (string iPDrained in MonitorsCallsByIP.Where(m => m.Value.IsDrained()).Select(m => m.Key).ToList())
        MonitorsCallsByIP.Remove(iPDrained);

      if (!MonitorsCallsByIP.TryGetValue(iP, out DOSMonitor monitorCalls))
        MonitorsCallsByIP.Add(iP, monitorCalls = new(COUNT_MAX_CALLS, COUNT_CALLS_DRAIN_PER_10_MINUTES));

      return monitorCalls.TryIncrement(1);
    }

    internal void SetPrice(long price, byte[] iDAccountService)
    {
      Blockchain blockchainParent = Network.BlockchainBToken.BlockchainParent;
      int height = blockchainParent.GetHeight();

      if (price < 0)
        throw new ProtocolException($"The price {price} is negative.", "price");

      if (!blockchainParent.IsBlockTipAtHeaderTip())
        throw new ProtocolException("The price can only be changed once the Bitcoin blocks are loaded.", "price");

      if (height < HeightPriceNext)
        throw new ProtocolException($"The price {PriceNext} is already announced for Bitcoin block {HeightPriceNext}.", "price");

      iDAccountService ??= IDAccountService;

      if (price > 0 && iDAccountService.All(b => b == 0))
        throw new ProtocolException("A price above zero needs the address that customers pay.", "address");

      if (PriceNext > 0 && !iDAccountService.IsAllBytesEqual(IDAccountService))
        throw new ProtocolException("The address can only be changed while the price is zero, because payments may be on their way.", "address");

      PriceLast = PriceNext;
      PriceNext = price;
      HeightPriceNext = height + COUNT_BLOCKS_ANNOUNCEMENT_PRICE;
      IDAccountService = iDAccountService;

      Network.SettingsStored.Upsert(new BsonDocument
      {
        ["_id"] = ID_PRICE,
        [NAME_FIELD_PRICE_LAST] = PriceLast,
        [NAME_FIELD_PRICE_NEXT] = PriceNext,
        [NAME_FIELD_HEIGHT_PRICE_NEXT] = HeightPriceNext,
        [NAME_FIELD_ID_ACCOUNT_SERVICE] = IDAccountService
      });
    }

    long GetPrice(int height)
    {
      return height < HeightPriceNext ? PriceLast : PriceNext;
    }

    internal async Task SendPrice(PeerBToken peer)
    {
      (long price, bool isSlotAvailable) = await Network.BlockchainBToken.RunLocked(() => (
        GetPrice(Network.BlockchainBToken.BlockchainParent.GetHeight()),
        Network.BlockchainBToken.IsAccountsAtTip()));

      lock (Network.LOCK_Peers)
      {
        List<Peer> peersInbound = GetPeersInbound();
        isSlotAvailable &= peersInbound.Count < CountMaxConnections || peersInbound.Any(p => !((PeerBToken)p).IsPaying);
      }

      peer.Challenge ??= RandomNumberGenerator.GetBytes(PriceMessage.LENGTH_CHALLENGE);

      await PriceMessage.SendPrice(peer, IDAccountService, price, isSlotAvailable, peer.Challenge, PriceNext, HeightPriceNext);
    }

    void ChangeValuesPaid(Block block, int sign)
    {
      if (IDAccountService.All(b => b == 0))
        return;

      foreach (BlockchainBToken.TXBToken tX in block.TXs.Skip(1).Cast<BlockchainBToken.TXBToken>())
      {
        long valuePaid = tX.GetValuePaid(IDAccountService);

        if (valuePaid == 0)
          continue;

        BsonDocument credit = LoadCredit(tX.IDAccountSource);

        credit[NAME_FIELD_VALUE_PAID] = credit[NAME_FIELD_VALUE_PAID].AsInt64 + sign * valuePaid;
        Network.CreditsInboundStored.Upsert(credit);
      }
    }

    BsonDocument LoadCredit(byte[] iDAccount)
    {
      return Network.CreditsInboundStored.FindById(iDAccount) ?? new BsonDocument
      {
        ["_id"] = iDAccount,
        [NAME_FIELD_VALUE_PAID] = 0L,
        [NAME_FIELD_VALUE_CHARGED] = 0L,
        [NAME_FIELD_HEIGHT_CHARGED] = 0
      };
    }

    void ChargeCustomers()
    {
      lock (Network.LOCK_Peers)
        foreach (PeerBToken peer in GetPeersInbound().Cast<PeerBToken>().Where(p => p.IDAccountPaying != null))
          peer.IsPaying = TryCharge(peer.IDAccountPaying, peer.GetIP());
    }

    bool TryCharge(byte[] iDAccount, string iP)
    {
      int height = Network.BlockchainBToken.BlockchainParent.GetHeight();
      long price = GetPrice(height);

      if (price == 0 || Network.BlockchainBToken.GetValuePaidPending(iDAccount, IDAccountService) is not long valuePending)
        return false;

      BsonDocument credit = LoadCredit(iDAccount);

      if (credit[NAME_FIELD_HEIGHT_CHARGED].AsInt32 >= height)
        return true;

      long value = credit[NAME_FIELD_VALUE_PAID].AsInt64 - credit[NAME_FIELD_VALUE_CHARGED].AsInt64;

      if (value < price && (value + valuePending < price || !IsCreditPendingAllowed(iDAccount, iP, height)))
        return false;

      credit[NAME_FIELD_VALUE_CHARGED] = credit[NAME_FIELD_VALUE_CHARGED].AsInt64 + price;
      credit[NAME_FIELD_HEIGHT_CHARGED] = height;
      Network.CreditsInboundStored.Upsert(credit);

      return true;
    }

    bool IsCreditPendingAllowed(byte[] iDAccount, string iP, int height)
    {
      foreach (string iPRenewed in CreditsPendingByIP.Where(c => height >= c.Value.height + COUNT_BLOCKS_RENEWAL_CREDIT_PENDING).Select(c => c.Key).ToList())
        CreditsPendingByIP.Remove(iPRenewed);

      CreditsPendingByIP.TryAdd(iP, (iDAccount, height));

      return CreditsPendingByIP[iP].iDAccount.IsAllBytesEqual(iDAccount)
        && height < CreditsPendingByIP[iP].height + COUNT_BLOCKS_CREDIT_PENDING;
    }

    internal async Task AdmitCustomer(PeerBToken peer, byte[] iDAccount)
    {
      if (peer.StateCurrent == Peer.StateProtocol.Handshake)
      {
        peer.IDAccountPaying = iDAccount;
        await AdmitPeer(peer);
        return;
      }

      await Network.BlockchainBToken.RunLocked(() =>
      {
        lock (Network.LOCK_Peers)
        {
          if (!Network.Peers.Contains(peer))
            return;

          if (FindPeerPaying(iDAccount) is Peer peerOlder && peerOlder != peer)
            EvictPeer(peerOlder);

          peer.IDAccountPaying = iDAccount;
          peer.IsPaying = TryCharge(iDAccount, peer.GetIP());
        }
      });
    }

    internal async Task AdmitPeer(PeerBToken peer)
    {
      await Network.BlockchainBToken.RunLocked(() => AssignSlot(peer));
      await peer.SocketCommunication.SendMessage(VerAckMessage.Command, 0, []);

      peer.CompleteHandshake();
    }

    void AssignSlot(PeerBToken peer)
    {
      bool isCustomer = peer.IDAccountPaying != null;

      lock (Network.LOCK_Peers)
      {
        if (!PeersHandshakeInbound.Contains(peer))
          throw new ProtocolException("The handshake has timed out.");

        if (!isCustomer && Network.Peers.Any(p => p.GetIP().Equals(peer.GetIP())))
          throw new ProtocolException("Another peer has the same IP address.");

        Peer peerReplaced = isCustomer ? FindPeerPaying(peer.IDAccountPaying) : null;
        List<Peer> peersInbound = GetPeersInbound();

        if (peerReplaced == null && peersInbound.Count >= CountMaxConnections)
        {
          List<Peer> peersReplaceable = isCustomer
            ? peersInbound.Where(p => !((PeerBToken)p).IsPaying).ToList()
            : GetPeersInboundUnprotected()
              .Where(p => DateTime.UtcNow - p.TimeConnected >= TimeSpan.FromSeconds(SECONDS_GRACE_EVICTION))
              .ToList();

          if (peersReplaceable.Count == 0)
            throw new ProtocolException("No inbound slot can be had.");

          peerReplaced = peersReplaceable[Random.Shared.Next(peersReplaceable.Count)];
        }

        if (isCustomer && !(peer.IsPaying = TryCharge(peer.IDAccountPaying, peer.GetIP())))
          throw new ProtocolException($"The credit of account {peer.IDAccountPaying.BinaryToBase58Check()} does not cover the price.");

        if (peerReplaced != null)
          EvictPeer(peerReplaced);

        peer.TimeConnected = DateTime.UtcNow;

        PeersHandshakeInbound.Remove(peer);
        Network.Peers.Add(peer);
      }
    }

    Peer FindPeerPaying(byte[] iDAccount)
    {
      return GetPeersInbound().Find(p => iDAccount.IsAllBytesEqual(((PeerBToken)p).IDAccountPaying));
    }

    void EvictPeer(Peer peer)
    {
      Network.Peers.Remove(peer);
      peer.Dispose();
    }

    List<Peer> GetPeersInbound()
    {
      return Network.Peers.Where(p => p.Connection == Peer.ConnectionType.INBOUND).ToList();
    }

    List<Peer> GetPeersInboundUnprotected()
    {
      List<Peer> peersCandidate = GetPeersInbound().Where(p => !((PeerBToken)p).IsPaying).ToList();

      List<Peer> peersBlockDelivered = peersCandidate
        .Where(p => ((BlockMessage)p.MessagesByCommand[BlockMessage.Command]).TimeDeliveredLast > DateTime.MinValue)
        .ToList();

      List<Peer> peersTXDelivered = peersCandidate
        .Where(p => ((TXMessage)p.MessagesByCommand[TXMessage.Command]).TimeDeliveredLast > DateTime.MinValue)
        .ToList();

      HashSet<Peer> peersProtected = peersBlockDelivered
        .OrderByDescending(p => ((BlockMessage)p.MessagesByCommand[BlockMessage.Command]).TimeDeliveredLast)
        .Take(COUNT_PEERS_PROTECTED_PER_CRITERION)
        .Concat(peersTXDelivered
          .OrderByDescending(p => ((TXMessage)p.MessagesByCommand[TXMessage.Command]).TimeDeliveredLast)
          .Take(COUNT_PEERS_PROTECTED_PER_CRITERION))
        .Concat(peersBlockDelivered.Union(peersTXDelivered)
          .OrderBy(p => p.TimeConnected)
          .Take(COUNT_PEERS_PROTECTED_PER_CRITERION))
        .ToHashSet();

      return peersCandidate.Except(peersProtected).ToList();
    }

    async Task StartPeerInbound(Peer peer)
    {
      try
      {
        await peer.Start(await Network.Blockchain.RunLocked(Network.Blockchain.GetHeight));
      }
      catch
      {
        peer.Dispose();
      }
      finally
      {
        lock (Network.LOCK_Peers)
          PeersHandshakeInbound.Remove(peer);
      }
    }
  }
}
