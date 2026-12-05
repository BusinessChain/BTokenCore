using LiteDB;

namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  BlockchainBToken BlockchainBToken;

  const string ID_CLIENT = "client";
  ILiteCollection<BsonDocument> SettingsStored;

  const int COUNT_SLOTS = 8;
  const int SECONDS_SLOT = 5;
  SchedulerSlots SchedulerSegments = new();
  SchedulerSlots SchedulerBlocks = new();
  int SecondsWaitMax;

  const int COUNT_BYTES_MAX_PART = BlockchainBToken.SIZE_BLOCK_MAX - PartMessage.LENGTH_HEADER;
  const int COUNT_BYTES_PART_FIRST = 16 * 1024;

  const int COUNT_MAX_BLOCKS_COMPACT = 2000;


  internal NetworkBToken(
    BlockchainBToken blockchain,
    ICommunication communication,
    int port,
    string[] seedAddresses)
    : base(
      blockchain,
      communication,
      new Configuration()
      {
        Port = port,
        MagicBytes = [0xB7, 0xD0, 0xC3, 0xE5],
        ProtocolVersion = 1,
        SeedAddresses = seedAddresses,
        NetworkServicesLocal = Configuration.NODE_NETWORK,
        NetworkServicesRemote = Configuration.NODE_NETWORK,
        CountMaxInboundConnections = 250,
        EnableRelay = true
      })
  {
    BlockchainBToken = blockchain;
    BlockchainBToken.OnBlockRolledBack += SchedulerSegments.DropItemsRolledBack;

    SecondsWaitMax = SchedulerSlots.GetSecondsWait(
      ConfigurationNetwork.CountMaxInboundConnections + ConfigurationNetwork.CountMaxOutboundConnections - COUNT_SLOTS);

    SettingsStored = Node.OpenDatabase("BTokenSettings").GetCollection<BsonDocument>("settingsNetwork");
    ConfigurationNetwork.IsClient = GetIsClientStored() ?? OperatingSystem.IsAndroid();
  }

  bool? GetIsClientStored()
  {
    return SettingsStored.FindById(ID_CLIENT)?["isClient"].AsBoolean;
  }

  internal void SetClientNextStart(bool isClient)
  {
    SettingsStored.Upsert(new BsonDocument
    {
      ["_id"] = ID_CLIENT,
      ["isClient"] = isClient
    });
  }

  internal Dictionary<string, object> GetSnapshotClient()
  {
    return new Dictionary<string, object>
    {
      ["isClient"] = ConfigurationNetwork.IsClient,
      ["isClientNextStart"] = GetIsClientStored() ?? ConfigurationNetwork.IsClient
    };
  }

  internal override void SendTX(byte[] tXRaw)
  {
    int index = 0;

    TX tX = BlockchainBToken.Parser.ParseTX(tXRaw, ref index, isCoinbase: false, verifySignatures: true);

    if (!BlockchainBToken.IsTXInPool(tX.Hash))
      BlockchainBToken.AddTX(tX, iPPeerRelaying: null);

    lock (LOCK_Peers)
      HashesOwn.Add(tX.Hash);

    QueueTXForRelay(tX);
  }

  protected override bool IsBlockMinedOwn(Block block)
  {
    return block.TXs.Count > 0
      && block.TXs[0].TXOutputs.OfType<TXOutputP2PKH>().Any(o => BlockchainBToken.MinerBToken.Wallet.IsKeyOwned(o.IDAccount));
  }

  void QueueTXForRelay(TX tX)
  {
    lock (LOCK_Peers)
      foreach (PeerBToken peer in Peers)
      {
        if (!RangeTXMessage.IsHashInRange(tX.Hash, peer.RangeTXReceived))
          continue;

        lock (peer.HashesTXRequested)
          if (peer.HashesTXRequested.ContainsKey(tX.Hash))
            continue;

        lock (peer.HashesTXQueued)
          peer.HashesTXQueued.Add(tX.Hash);
      }
  }

  protected override Peer CreatePeer(
    ISocketCommunication socketCommunication,
    Peer.ConnectionType connection)
  {
    return new PeerBToken(this, socketCommunication, connection);
  }
}
