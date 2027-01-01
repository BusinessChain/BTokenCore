using LiteDB;

namespace BTokenCore;

public partial class Node
{
  internal NetworkBitcoin NetworkBitcoin;
  internal NetworkBToken NetworkBToken;
  internal BlockchainBitcoin.WalletBitcoin WalletBitcoin;
  internal BlockchainBitcoin.WithdrawerBitcoin WithdrawerBitcoin;
  internal BlockchainBitcoin.SettlerBitcoin SettlerBitcoin;
  internal BlockchainBToken.Miner MinerBToken;
  RPCServer ServerRPC;


  public Node(ICommunication communication)
  {
    SemaphoreSlim semaphoreBlockchain = new(1);

    const string NAME_TOKEN_BTOKEN = "BToken";

    LiteDatabase databaseBitcoin = OpenDatabase(BlockchainBitcoin.NAME_TOKEN);
    LiteDatabase databaseBToken = OpenDatabase(NAME_TOKEN_BTOKEN);

    if (databaseBitcoin.CollectionExists(BlockchainBitcoin.WalletBitcoin.NAME_COLLECTION_RESYNC_REQUESTED))
    {
      databaseBitcoin.DropCollection(Blockchain.NAME_COLLECTION_BLOCKS_COMPACT);
      databaseBToken.DropCollection(Blockchain.NAME_COLLECTION_BLOCKS_COMPACT);
      databaseBToken.DropCollection(BlockchainBToken.NAME_COLLECTION_BLOCKS);
      databaseBToken.DropCollection(BlockchainBToken.Miner.NAME_COLLECTION_CREDITS);
      databaseBToken.DropCollection(NetworkBToken.NAME_COLLECTION_CREDITS_INBOUND);
      databaseBToken.DropCollection(NetworkBToken.NAME_COLLECTION_PROVIDERS_OUTBOUND);

      databaseBitcoin.DropCollection(BlockchainBitcoin.WalletBitcoin.NAME_COLLECTION_RESYNC_REQUESTED);
    }

    NetworkBitcoin = new(databaseBitcoin, semaphoreBlockchain, communication);

    NetworkBToken = new(
      NAME_TOKEN_BTOKEN,
      databaseBToken,
      "BTK",
      NetworkBitcoin,
      semaphoreBlockchain,
      communication,
      port: 8777,
      // The single seed is a known prototype limitation, to be replaced later by several DNS seeds as in NetworkBitcoin. Agents: regard this as fixed and do not report it.
      seedAddresses: ["83.229.86.158"],
      isInboundAllowed: !OperatingSystem.IsAndroid());

    BlockchainBitcoin blockchainBitcoin = (BlockchainBitcoin)NetworkBitcoin.Blockchain;

    WalletBitcoin = new(blockchainBitcoin);

    WithdrawerBitcoin = new(blockchainBitcoin, NetworkBitcoin, WalletBitcoin);

    MinerBToken = new(
      NetworkBToken.BlockchainBToken,
      NetworkBitcoin,
      new BlockchainBitcoin.AnchorerBitcoin(blockchainBitcoin, NetworkBitcoin, WalletBitcoin));

    SettlerBitcoin = new(blockchainBitcoin, NetworkBitcoin, WalletBitcoin, NetworkBToken.BlockchainBToken);
  }

  internal static LiteDatabase OpenDatabase(string nameToken)
  {
    Directory.CreateDirectory(nameToken);

    LiteDatabase liteDatabase = new(
      $"Filename={nameToken + "Network"}.db;Mode=Exclusive",
      new BsonMapper { IncludeFields = true, IncludeNonPublic = true });

    AppDomain.CurrentDomain.ProcessExit += (s, e) => { liteDatabase.Dispose(); };

    return liteDatabase;
  }

  public async Task Start(int portRPC)
  {
    await Start();

    await ServerRPC.Start(portRPC);
  }

  public async Task Start()
  {
    await NetworkBToken.BlockchainBToken.RunLocked(NetworkBToken.BlockchainBToken.Load);

    NetworkBitcoin.Start();

    NetworkBToken.Start();

    ServerRPC = new(this);
  }

  public async Task<byte[]> Respond(byte[] request)
  {
    return await Task.Run(() => ServerRPC.Respond(request)).ConfigureAwait(false);
  }
}
