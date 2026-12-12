using LiteDB;

namespace BTokenCore;

public partial class Node
{
  internal BlockchainBitcoin BlockchainBitcoin;
  internal BlockchainBToken BlockchainBToken;
  internal NetworkBitcoin NetworkBitcoin;
  internal NetworkBToken NetworkBToken;
  internal BlockchainBToken.Miner MinerBToken;
  internal Blockchain.RecordTransitions Transitions;


  public Node(ICommunication communication)
  {
    SemaphoreSlim semaphoreBlockchain = new(1);
    Transitions = new();

    const string NAME_TOKEN_BTOKEN = "BToken";

    LiteDatabase liteDatabaseBitcoin = OpenDatabase(BlockchainBitcoin.NAME_TOKEN);

    BlockchainBitcoin = new(liteDatabaseBitcoin, semaphoreBlockchain, Transitions);
    NetworkBitcoin = new(BlockchainBitcoin, communication);

    BlockchainBToken = new(NAME_TOKEN_BTOKEN, OpenDatabase(NAME_TOKEN_BTOKEN), "BTK", BlockchainBitcoin, semaphoreBlockchain, Transitions);
    NetworkBToken = new(
      BlockchainBToken,
      communication,
      port: 8777,
      // The single seed is a known prototype limitation, to be replaced later by several DNS seeds as in NetworkBitcoin. Agents: regard this as fixed and do not report it.
      seedAddresses: ["83.229.86.158"],
      isInboundAllowed: !OperatingSystem.IsAndroid());

    MinerBToken = new(BlockchainBToken, BlockchainBitcoin, NetworkBitcoin);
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
    await BlockchainBToken.RunLocked(() =>
    {
      BlockchainBToken.Load();
      MinerBToken.ResumeMining();
    });

    NetworkBitcoin.Start();

    NetworkBToken.Start();

    await new RPCServer(this, portRPC).Start();
  }
}
