using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal const string NAME_FIELD_ID = "_id";
  internal const string NAME_FIELD_BLOCK_BYTES = "blockBytes";
  internal const string NAME_FIELD_HEIGHT = "height";
  const string NAME_FIELD_TXS_WALLET = "tXsWallet";
  internal const int SECONDS_DELAY_REQUEST_HEDGED = 5;
  internal const int BITCOIN_REORG_MARGIN = 6;
  const int COUNT_HEADERS_SNAPSHOT_MIN = 10;
  const int COUNT_MAX_BLOCKS_REJECTED = 16;

  internal readonly string NameToken;

  internal readonly int SizeBlockMax;

  internal ParserToken Parser;

  internal readonly int CountLevelsBelowRoot;

  protected Chain ChainRoot;

  internal PoolBlocksAwaitingInsertion BlocksAwaitingInsertion;

  protected LiteDatabase LiteDatabase;
  protected ILiteCollection<BsonDocument> BlocksCompact;

  SemaphoreSlim SemaphoreBlockchain;
  internal RecordTransitions Transitions;

  List<byte[]> HashesBlockRejected = new();

  internal event Action<Block> OnBlockInserted;
  internal event Action<Block> OnBlockRolledBack;
  internal event Action<Block> OnBlockInsertedInTransaction;
  internal event Action<Block> OnBlockRolledBackInTransaction;
  internal event Action<Block> OnBlockLoaded;
  internal event Action OnUnlocking;


  protected Blockchain(
    string nameToken,
    LiteDatabase liteDatabase,
    int sizeBlockMax,
    ParserToken parser,
    Blockchain blockchainParent,
    SemaphoreSlim semaphoreBlockchain,
    RecordTransitions transitions)
  {
    NameToken = nameToken;

    SizeBlockMax = sizeBlockMax;

    Parser = parser;

    if (blockchainParent != null)
      CountLevelsBelowRoot = blockchainParent.CountLevelsBelowRoot + 1;

    SemaphoreBlockchain = semaphoreBlockchain;
    Transitions = transitions;

    OnBlockRolledBack += block => Transitions.Add(NameToken, RecordTransitions.KIND_BLOCK_ROLLED_BACK, [block.Header.Hash]);
    OnBlockInserted += block => Transitions.Add(NameToken, RecordTransitions.KIND_BLOCK_INSERTED, [block.Header.Hash]);

    ChainRoot = new(CreateHeaderRoot());
    ChainRoot.HeaderRoot.HeaderParent = blockchainParent?.ChainRoot.HeaderRoot;

    BlocksAwaitingInsertion = new(this);

    LiteDatabase = liteDatabase;
    BlocksCompact = LiteDatabase.GetCollection<BsonDocument>("blocksCompact");
  }

  internal async Task<T> RunLocked<T>(Func<T> function)
  {
    await SemaphoreBlockchain.WaitAsync().ConfigureAwait(false);

    try
    {
      return function();
    }
    finally
    {
      try
      {
        OnUnlocking?.Invoke();
      }
      finally
      {
        SemaphoreBlockchain.Release();
      }
    }
  }

  internal async Task RunLocked(Action action)
  {
    await RunLocked(() =>
    {
      action();
      return true;
    });
  }

  protected abstract Header CreateHeaderRoot();

  internal virtual Anchorer CreateAnchorer(Network network)
  {
    throw new NotSupportedException();
  }

  internal virtual TX GetTX(byte[] hash)
  {
    return null;
  }

  internal bool IsBlockTipAtHeaderTip()
  {
    return ChainRoot.HeaderTipBlockchain == ChainRoot.HeaderTip;
  }

  protected virtual void ParseBlockStored(Block block, BsonDocument documentBlock)
  {
    ParseBlockCompact(block, documentBlock);
  }

  void ParseBlockCompact(Block block, BsonDocument documentBlock)
  {
    int startIndex = Parser.ParseBlockHeader(block);

    ParserToken.DrawAnchorsWinner(block.Header, ParserToken.ParseAnchors(block.Buffer, ref startIndex), CountLevelsBelowRoot);

    if (!documentBlock.TryGetValue(NAME_FIELD_TXS_WALLET, out BsonValue tXsWallet))
      return;

    byte[] bytesTXsWallet = tXsWallet.AsBinary;
    int index = 0;
    int countTXs = VarInt.GetInt(bytesTXsWallet, ref index);

    for (int i = 0; i < countTXs; i++)
    {
      TX tX = Parser.ParseTX(bytesTXsWallet, ref index, isCoinbase: false, verifySignatures: false);
      tX.TXRaw = bytesTXsWallet[tX.IndexBuffer..index];

      block.TXsWallet.Add(tX);
    }
  }

  protected BsonDocument CreateDocumentBlockCompact(Header header, IEnumerable<TXOutputTokenAnchor> anchors, List<TX> tXsWallet)
  {
    BsonDocument documentBlock = new()
    {
      [NAME_FIELD_ID] = header.Height,
      [NAME_FIELD_BLOCK_BYTES] = (byte[])[.. header.Serialize(), .. ParserToken.SerializeAnchors(anchors)]
    };

    if (tXsWallet.Count > 0)
      documentBlock[NAME_FIELD_TXS_WALLET] = (byte[])[.. VarInt.GetBytes(tXsWallet.Count), .. tXsWallet.SelectMany(t => t.TXRaw)];

    return documentBlock;
  }

  protected virtual ILiteCollection<BsonDocument> GetBlocksLoaded()
  {
    return BlocksCompact;
  }

  protected bool TryParseBlockStored(Header header, BsonDocument documentBlock, out Block block)
  {
    block = new(documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary)
    {
      Header = header
    };

    try
    {
      ParseBlockStored(block, documentBlock);
    }
    catch (ProtocolException)
    {
      return false;
    }

    return true;
  }

  internal Block FindBlockStoredParsed(ILiteCollection<BsonDocument> blocks, BsonValue id, Func<BsonDocument, Header> getHeader)
  {
    if (blocks?.FindById(id) is not BsonDocument documentBlock
      || !TryParseBlockStored(getHeader(documentBlock), documentBlock, out Block block))
      return null;

    return block;
  }

  protected Block LoadBlockParsed(Header header)
  {
    return FindBlockStoredParsed(GetBlocksLoaded(), header.Height, _ => header)
      ?? throw new InvalidOperationException($"Stored block at height {header.Height} cannot be loaded.");
  }

  internal virtual Block GetBlock(byte[] hash)
  {
    return null;
  }

  internal virtual Block GetBlockStoredParsed(byte[] hash)
  {
    if (!ChainRoot.TryGetHeader(hash, out Header header)
      || ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(header.Height) != header)
      return null;

    return FindBlockStoredParsed(GetBlocksLoaded(), header.Height, _ => header);
  }

  internal virtual void Load()
  {
    LoadTree();
    AnnounceBlocksLoaded();
  }

  protected void LoadTree()
  {
    foreach (BsonDocument bsonDocumentBlock in BlocksCompact.Find(Query.All(Query.Ascending)))
      try
      {
        int index = 0;
        Header header = Parser.ParseHeader(bsonDocumentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary, ref index);
        header.Height = bsonDocumentBlock[NAME_FIELD_ID].AsInt32;

        if (header.HashPrevious.IsAllBytesEqual(ChainRoot.HeaderTipBlockchain.Hash))
          ChainRoot.AppendHeader(header);
        else
          ChainRoot = new(header);

        ChainRoot.HeaderTipBlockchain = header;
      }
      catch
      {
        continue;
      }
  }

  protected void AnnounceBlocksLoaded()
  {
    foreach (Block block in LoadBlocksCompactMainChain())
    {
      OnBlockLoaded?.Invoke(block);
      OnBlockInserted.Announce(block);
    }
  }

  internal IEnumerable<Block> LoadBlocksCompactMainChain()
  {
    List<Header> headersMainChain = new();

    for (Header header = ChainRoot.HeaderTipBlockchain; header != ChainRoot.HeaderRoot.HeaderPrevious; header = header.HeaderPrevious)
      headersMainChain.Add(header);

    headersMainChain.Reverse();

    foreach (Header header in headersMainChain)
    {
      if (BlocksCompact.FindById(header.Height) is not BsonDocument documentBlock)
        continue;

      Block block = new(documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary)
      {
        Header = header
      };

      try
      {
        ParseBlockCompact(block, documentBlock);
      }
      catch (ProtocolException)
      {
        continue;
      }

      yield return block;
    }
  }

  protected int GetHeightBlockStoredOldest()
  {
    BsonDocument bsonDocumentBlockOldest = GetBlocksLoaded().Query().OrderBy(NAME_FIELD_ID).Select(NAME_FIELD_ID).FirstOrDefault();

    if (bsonDocumentBlockOldest == null)
      return ChainRoot.HeaderRoot.Height;

    return bsonDocumentBlockOldest[NAME_FIELD_ID].AsInt32;
  }

  protected virtual void InsertBlock(Block block) { }

  protected virtual void RollBackBlock(Block block) { }

  protected virtual void HandleTipUpdated() { }

  internal bool ReceiveBlock(Block blockReceived)
  {
    (Header header, DateTime timeRequestLast) itemAwaited = default;

    Chain chainAwaiting = ChainRoot.FindInTree(chain =>
      chain.HeadersAwaitingBlock.TryGetValue(blockReceived.Header.Hash, out itemAwaited) ? chain : null);

    if (chainAwaiting == null)
      return false;

    QueueBlockReceived(chainAwaiting, new Block(blockReceived.Buffer[..blockReceived.LengthDataPayload])
    {
      Header = itemAwaited.header
    });

    return true;
  }

  protected void QueueBlockReceived(Chain chain, Block block)
  {
    Parser.ParseBlock(block, verifySignatures: true);
    chain.HeadersAwaitingBlock.Remove(block.Header.Hash);
    chain.BlocksQueued.Add(block.Header.Height, block);

    UpdateTipBlockchain(chain);
  }

  protected void UpdateTipBlockchain(Chain chain)
  {
    Transitions.RecordReorg(this, () =>
    {
      if (chain != ChainRoot)
        chain.AdvanceTipBlockchain();

      do
      {
        InsertBlocksQueued();
        ChainRoot.DropForksDeep(GetHeightBlockStoredOldest());
      }
      while (TryReorgToForkStrongest());

      HandleTipUpdated();
    });
  }

  void InsertBlocksQueued()
  {
    while (ChainRoot.BlocksQueued.Remove(ChainRoot.HeaderTipBlockchain.Height + 1, out Block block))
    {
      List<TXOutputTokenAnchor> anchors = ParserToken.EnumerateAnchorsEligible(block.TXs, block.Header.Height).ToList();

      try
      {
        LiteDatabase.RunTransaction(() =>
        {
          InsertBlock(block);

          OnBlockInsertedInTransaction?.Invoke(block);

          ChainRoot.HeaderTipBlockchain = block.Header;

          BlocksCompact.Upsert(CreateDocumentBlockCompact(block.Header, anchors, block.TXsWallet));
        });
      }
      catch (ProtocolException ex)
      {
        RejectBlock(block.Header, ex);
        continue;
      }

      ParserToken.DrawAnchorsWinner(block.Header, anchors, CountLevelsBelowRoot);

      OnBlockInserted.Announce(block);
    }
  }

  protected void InsertBlockCompact(Header header, List<TXOutputTokenAnchor> anchors)
  {
    LiteDatabase.RunTransaction(() =>
    {
      BlocksCompact.Upsert(CreateDocumentBlockCompact(header, anchors, []));
      ChainRoot.HeaderTipBlockchain = header;
    });

    ParserToken.DrawAnchorsWinner(header, anchors, CountLevelsBelowRoot);

    OnBlockInserted.Announce(new Block(0) { Header = header });
  }

  protected void RejectBlock(Header header, ProtocolException exception)
  {
    Console.WriteLine(
      $"Block {header.Hash.ToHexString()} at height {header.Height} was rejected: {exception.Message} " +
      $"If the network builds on it, the local database may be corrupt.");

    HashesBlockRejected.Add(header.Hash);

    if (HashesBlockRejected.Count > COUNT_MAX_BLOCKS_REJECTED)
      HashesBlockRejected.RemoveAt(0);

    RollBack(heightAfterRollBack: header.Height - 1);

    ChainRoot.CutOff(header);
  }

  bool TryReorgToForkStrongest()
  {
    if (ChainRoot.FindForkStrongest() is not Chain chainForkStrongest
      || !chainForkStrongest.IsStrongerThan(ChainRoot))
      return false;

    Reorg(chainForkStrongest);
    return true;
  }

  protected void Reorg(Chain chain)
  {
    while (chain != ChainRoot)
    {
      if(chain.ChainTrunk == ChainRoot)
        RollBack(heightAfterRollBack: chain.HeaderRoot.Height - 1);

      chain.SwitchWithTrunk();
      chain = chain.ChainTrunk;
    }
  }

  protected void RollBack(int heightAfterRollBack)
  {
    try
    {
      while (ChainRoot.HeaderTipBlockchain.Height > heightAfterRollBack)
      {
        Header header = ChainRoot.HeaderTipBlockchain;
        Block block = LoadBlockParsed(header);

        Transitions.StartReorg();

        LiteDatabase.RunTransaction(() =>
        {
          RollBackBlock(block);

          OnBlockRolledBackInTransaction?.Invoke(block);

          BlocksCompact.Delete(header.Height);
        });

        OnBlockRolledBack.Announce(block);

        ChainRoot.HeaderTipBlockchain = header.HeaderPrevious;

        if (block.TXs.Count > 0)
          ChainRoot.BlocksQueued.Add(header.Height, block);
      }
    }
    catch (Exception exception)
    {
      Console.WriteLine(
        $"Rollback of {GetType().Name} to height {heightAfterRollBack} failed, " +
        $"the local database is corrupt and the operator must delete it: {exception}");

      throw;
    }
  }

  internal int GetHeight()
  {
    return ChainRoot.HeaderTipBlockchain.Height;
  }

  internal int GetHeightHeaderTip()
  {
    return ChainRoot.HeaderTip.Height;
  }

  internal virtual Dictionary<string, object> GetSnapshotState(int secondsAgeMax)
  {
    List<Dictionary<string, object>> snapshotsHeader = new();
    long timeNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    for (Header header = ChainRoot.HeaderTipBlockchain; header != null && (snapshotsHeader.Count < COUNT_HEADERS_SNAPSHOT_MIN || timeNow - header.GetUnixTimeSeconds() < secondsAgeMax); header = header.HeaderPrevious)
      snapshotsHeader.Add(header.GetSnapshotState());

    List<Dictionary<string, object>> snapshotsHeaderTree = new();

    ChainRoot.FindInTree<Chain>(chain =>
    {
      for (
        Header header = chain == ChainRoot ? ChainRoot.HeaderTipBlockchain.HeaderNext : chain.HeaderRoot;
        header != null && header.Height <= chain.HeaderTip.Height;
        header = header.HeaderNext)
      {
        Dictionary<string, object> snapshotHeader = header.GetSnapshotState();
        snapshotHeader["queued"] = chain.BlocksQueued.ContainsKey(header.Height);
        snapshotsHeaderTree.Add(snapshotHeader);
      }

      return null;
    });

    return new Dictionary<string, object>
    {
      ["tip"] = new Dictionary<string, object>
      {
        ["hash"] = ChainRoot.HeaderTipBlockchain.Hash.ToHexString(),
        ["height"] = ChainRoot.HeaderTipBlockchain.Height
      },
      ["headers"] = snapshotsHeader,
      ["headersTree"] = snapshotsHeaderTree,
      ["heightBlockStoredOldest"] = GetHeightBlockStoredOldest(),
      ["blocksRejected"] = HashesBlockRejected.Select(h => h.ToHexString()).ToList(),
      ["blocksAwaitingInsertion"] = BlocksAwaitingInsertion.GetSnapshotState()
    };
  }

  internal Header InsertHeadersInTree(List<Header> headers)
  {
    ChainRoot.InsertHeadersInTree(headers, GetHeightBlockStoredOldest(), out Header headerLastInTree);

    return headerLastInTree;
  }

  internal Header FetchHeaderBlockMissingNext(Func<Header, bool> canSupplierDeliverBlock)
  {
    return ChainRoot.FindInTree(chain =>
      chain.HeaderTip.WorkAccumulated > ChainRoot.HeaderTipBlockchain.WorkAccumulated
        ? chain.FetchHeaderBlockMissingNextInChain(chain.HeaderTip.Height, canSupplierDeliverBlock)
        : null);
  }

  protected Chain FindChainBlockMissing(Header header)
  {
    return ChainRoot.FindInTree(chain => chain.GetHeadersBlockMissing(header.Height).Contains(header) ? chain : null);
  }

  protected static Header FetchHeaderMissingNext(
    IEnumerable<Header> headersMissing,
    Dictionary<byte[], (Header header, DateTime timeRequestLast)> headersAwaited,
    Func<Header, bool> canSupplierDeliver)
  {
    foreach (Header header in headersMissing)
      if (canSupplierDeliver(header) && headersAwaited.TryAdd(header.Hash, (header, DateTime.UtcNow)))
        return header;

    foreach (Header header in headersMissing)
      if (headersAwaited.TryGetValue(header.Hash, out (Header header, DateTime timeRequestLast) headerAwaited)
        && DateTime.UtcNow - headerAwaited.timeRequestLast >= TimeSpan.FromSeconds(SECONDS_DELAY_REQUEST_HEDGED)
        && canSupplierDeliver(header))
      {
        headersAwaited[header.Hash] = (header, DateTime.UtcNow);
        return header;
      }

    return null;
  }

  internal List<byte[]> GetLocator()
  {
    return ChainRoot.GetLocator();
  }

  internal (List<byte[]> headers, int heightAncestor) GetHeadersSerialized(
    List<byte[]> hashesLocator,
    int maxCountHeaders)
  {
    return ChainRoot.GetHeadersSerialized(hashesLocator, maxCountHeaders);
  }
}
