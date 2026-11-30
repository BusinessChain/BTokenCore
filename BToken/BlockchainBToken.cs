using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal byte[] IDToken;

  const int SIZE_BLOCK_MAX = 1 << 20;

  const long COUNT_BYTES_MAX_POOL = 100 * SIZE_BLOCK_MAX;

  const long BLOCK_REWARD_INITIAL = 20_000_000_000;
  const int PERIOD_HALVENING_BLOCK_REWARD = 52500;
  const long SUPPLY_MAX = 2 * BLOCK_REWARD_INITIAL * PERIOD_HALVENING_BLOCK_REWARD;

  const int COUNT_BITS_INDEX_SEGMENT = 11;
  const int COUNT_SEGMENTS = 1 << COUNT_BITS_INDEX_SEGMENT;
  const int COUNT_MAX_BLOCKS_STORED = COUNT_SEGMENTS + BITCOIN_REORG_MARGIN;

  Blockchain BlockchainParent;

  protected DatabaseAccounts Accounts = new();
  protected SynchronizerAccounts Synchronizer;

  PoolTXBToken TXPool;

  protected ILiteCollection<BsonDocument> BlocksStored;
  protected ILiteCollection<BsonDocument> BlocksStoredAwaitingAnchor;
  const string NAME_FIELD_HEIGHT = "height";
  const string NAME_FIELD_LOCK_TIME_ANCHOR = "lockTimeAnchor";

  const byte TYPE_EVENT_BLOCK_BITCOIN = 1;
  const byte TYPE_EVENT_ROLLBACK_BITCOIN = 2;
  const byte TYPE_EVENT_BLOCK_BTOKEN = 3;

  uint NumberNodeLean;
  (byte[] hash, int height) TipLean;
  Dictionary<byte[], bool> ResultsAccept = new(new EqualityComparerByteArray());
  bool IsLoading;


  internal BlockchainBToken(
    string nameToken,
    LiteDatabase liteDatabase,
    string iDToken,
    Blockchain blockchainParent,
    SemaphoreSlim semaphoreBlockchain)
    : base(nameToken, liteDatabase, SIZE_BLOCK_MAX, new ParserBToken(iDToken), blockchainParent, semaphoreBlockchain)
  {
    IDToken = ((ParserBToken)Parser).IDToken;

    BlockchainParent = blockchainParent;

    BlocksStored = LiteDatabase.GetCollection<BsonDocument>("blocks");
    BlocksStoredAwaitingAnchor = LiteDatabase.GetCollection<BsonDocument>("blocksAwaitingAnchor");

    TXPool = new PoolTXBToken(Accounts, COUNT_BYTES_MAX_POOL);
    Synchronizer = new SynchronizerAccounts(this);

    OnBlockInserted += TXPool.RemoveTXs;
    OnBlockRolledBack += block =>
    {
      if (Synchronizer.IsAccountsAtTip())
        TXPool.ReturnTXs(block);
    };

    blockchainParent.OnBlockInserted += HandleBlockParentInserted;
    blockchainParent.OnBlockRolledBack += RemoveHeaderPlaceholder;

    Accounts.Load(LiteDatabase);

    NumberNodeLean = LeanModel.CreateNode(this, ChainRoot.HeaderRoot.Hash, IDToken);
    TipLean = (ChainRoot.HeaderRoot.Hash, ChainRoot.HeaderRoot.Height);
  }

  protected override Header CreateHeaderRoot()
  {
    HeaderBToken header = new()
    {
      HashPrevious = new byte[Crypto.LENGTH_HASH256],
      MerkleRoot = new byte[Crypto.LENGTH_HASH256],
      HashAccounts = DatabaseAccounts.ComputeHashSegmentEmpty(),
      Nonce = BitConverter.ToUInt32(((ParserBToken)Parser).IDToken)
    };

    header.ComputeHash();

    return header;
  }

  internal TXBToken CreateTXBTokenUnsigned(byte[] keyPublic, long fee, List<TXOutputP2PKH> tXOutputs)
  {
    if (TXPool.LoadAccountPending(Crypto.ComputeHash160(keyPublic)) is not Account account)
      throw new ProtocolException($"The account of the key {Convert.ToHexString(keyPublic)} does not exist.", "keyPublic");

    TXBToken tX = new()
    {
      KeyPublic = keyPublic,
      HeightAccountCreated = account.HeightAccountCreated,
      Nonce = account.Nonce,
      Fee = fee
    };

    tX.TXOutputs.AddRange(tXOutputs);

    tX.SerializeUnsigned();

    return tX;
  }

  internal Account GetAccount(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.LoadAccountNext(iDAccount);
  }

  internal Block GetBlockTXsAccount(byte[] iDAccount, int height)
  {
    if (height > ChainRoot.HeaderTipBlockchain.Height
      || GetBlock(ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(height).Hash) is not Block block)
      return null;

    Parser.ParseBlock(block, verifySignatures: false);

    block.TXs = block.TXs.Cast<TXBToken>()
      .Where(t => t.IDAccountSource.IsAllBytesEqual(iDAccount) || t.TXOutputs.OfType<TXOutputP2PKH>().Any(o => o.IDAccount.IsAllBytesEqual(iDAccount)))
      .ToList<TX>();

    return block;
  }

  internal long? GetBalanceAccount(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return TXPool.LoadAccountPending(iDAccount)?.Balance ?? 0;
  }

  internal long GetValueIncomingPending(byte[] iDAccount)
  {
    return TXPool.GetValueIncomingPending(iDAccount);
  }

  protected override void InsertBlock(Block block)
  {
    BlocksStoredAwaitingAnchor.Delete(block.Header.Hash);

    BlocksStored.Upsert(CreateDocumentBlockStored(block));

    if (!Synchronizer.IsAccountsAtTip())
      return;

    int heightPrune = block.Header.Height - COUNT_MAX_BLOCKS_STORED + 1;

    BlocksStored.DeleteMany(Query.LT(NAME_FIELD_ID, heightPrune));
    BlocksStoredAwaitingAnchor.DeleteMany(Query.LT(NAME_FIELD_HEIGHT, heightPrune));

    Accounts.InsertBlock(block);
  }

  protected override void RollBackBlock(Block block)
  {
    StoreBlockAwaitingAnchor(block, null);

    Synchronizer.RollBack(block.Header);

    BlocksStored.Delete(block.Header.Height);
  }

  internal byte[] GetSegmentSweptByBlock(byte[] hashBlock)
  {
    return Synchronizer.GetSegmentSweptByBlock(hashBlock);
  }

  internal byte[] GetBlocksCompactSerialized(byte[] hash, int countBlocksCompactMax, int sizeBlocksCompactMax)
  {
    if (!ChainRoot.TryGetHeader(hash, out Header header)
      || ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(header.Height) != header)
      return null;

    List<byte[]> blocksCompact = new();
    int countBytes = VarInt.GetBytes(countBlocksCompactMax).Length;

    for (int height = header.Height + 1; blocksCompact.Count < countBlocksCompactMax; height++)
    {
      if (BlocksCompact.FindById(height) is not BsonDocument documentBlock)
        break;

      byte[] bytesBlockCompact = documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary;

      if (countBytes + bytesBlockCompact.Length > sizeBlocksCompactMax)
        break;

      blocksCompact.Add(bytesBlockCompact);
      countBytes += bytesBlockCompact.Length;
    }

    if (blocksCompact.Count == 0)
      return null;

    return [.. VarInt.GetBytes(blocksCompact.Count), .. blocksCompact.SelectMany(c => c)];
  }

  internal Header FetchHeaderSweepMissingNext(Func<Header, bool> canSupplierDeliver)
  {
    return Synchronizer.FetchHeaderSweepMissingNext(canSupplierDeliver);
  }

  internal void AddSegmentDownload(byte[] hashBlock, byte[] buffer, int length)
  {
    Synchronizer.AddSegmentDownload(hashBlock, buffer, length);
  }

  internal void AddTX(TX tX)
  {
    if (!Synchronizer.IsAccountsAtTip())
      throw new ProtocolException($"TX {tX.Hash.ToHexString()} cannot be verified without account database.");

    TXPool.AddTX(tX);
  }

  internal override void Load()
  {
    LoadTree();

    for (Header header = ChainRoot.HeaderTipBlockchain; header != ChainRoot.HeaderRoot; header = header.HeaderPrevious)
      ResultsAccept[header.Hash] = true;

    Synchronizer.Load();

    IsLoading = true;
    BlockchainParent.Load();
    IsLoading = false;

    RollBackUnanchored();

    AnnounceBlocksLoaded();

    UpdateTipBlockchain(ChainRoot);

    Synchronizer.Start();
  }

  void RollBackUnanchored()
  {
    Header header = ChainRoot.HeaderTip;

    while (header.HeaderParent == null && BlocksStored.FindById(header.Height) != null)
      header = header.HeaderPrevious;

    if (header.HeaderNext != null)
      RemoveHeader(ChainRoot, header.HeaderNext);
  }

  internal override TX GetTX(byte[] hash)
  {
    if (TXPool.TXsByHash.TryGetValue(hash, out (TXBToken tX, int sequenceNumberTX) tXsByHashItem))
      return tXsByHashItem.tX;

    return null;
  }

  internal bool IsTXInPool(byte[] hash)
  {
    return TXPool.TXsByHash.ContainsKey(hash);
  }

  internal List<byte[]> GetHashesTXNotInPool(List<byte[]> hashes)
  {
    return hashes.Where(h => !IsTXInPool(h)).ToList();
  }

  internal List<TXBToken> GetTXsRanked(HashSet<byte[]> hashes)
  {
    return TXPool.GetTXsRanked().Where(t => hashes.Contains(t.Hash)).ToList();
  }

  internal double GetFeePerByteMin()
  {
    return TXPool.GetFeePerByteMin();
  }

  internal Block CreateBlockNext(byte[] iDAccountCoinbase)
  {
    int height = ChainRoot.HeaderTipBlockchain.Height + 1;

    Block block = new(SizeBlockMax);

    int countBytesTXsMax = block.Buffer.Length
      - HeaderBToken.COUNT_HEADER_BYTES
      - VarInt.GetBytes(int.MaxValue).Length
      - TXBToken.LENGTH_TX_COINBASE;

    block.TXs = TXPool.GetTXs(countBytesTXsMax);

    block.TXs.Insert(0, CreateTXCoinbase(iDAccountCoinbase, height, block.TXs.Sum(t => t.Fee), Accounts.LoadRentSweep(height)));

    HeaderBToken header = new()
    {
      Height = height,
      HashPrevious = ChainRoot.HeaderTipBlockchain.Hash,
      MerkleRoot = block.ComputeMerkleRoot(),
      HashAnchors = ParserToken.ComputeHashAnchors(ParserToken.EnumerateAnchorsEligible(block.TXs, height))
    };

    block.Header = header;

    header.HashAccounts = Accounts.ComputeHash(block);

    return block;
  }

  TXBToken CreateTXCoinbase(byte[] iDAccountCoinbase, int height, long fees, long rent)
  {
    TXOutputP2PKH outputCoinbase = new(GetBlockReward(height) + fees + rent, iDAccountCoinbase);

    TXBToken tXCoinbase = new()
    {
      HeightAccountCreated = height
    };

    tXCoinbase.TXOutputs.Add(outputCoinbase);

    tXCoinbase.SerializeUnsigned();

    return tXCoinbase;
  }

  static long GetBlockReward(int height)
  {
    int countHalvings = height / PERIOD_HALVENING_BLOCK_REWARD;

    if (countHalvings >= 64)
      return 0;

    return BLOCK_REWARD_INITIAL >> countHalvings;
  }

  // Coinbase fields besides outputs stay unchecked: a coinbase spends no account, so nothing can be replayed.
  static void VerifyCoinbase(Block block, long rent)
  {
    long fee = 0;

    for (int i = 1; i < block.TXs.Count; i += 1)
    {
      if (block.TXs[i].Fee > SUPPLY_MAX - fee)
        throw new ProtocolException($"Fees of block exceed supply max.");

      fee += block.TXs[i].Fee;
    }

    if (GetBlockReward(block.Header.Height) + fee + rent != block.TXs[0].GetValueOutputs())
      throw new ProtocolException($"Output values of coinbase not equal to blockReward plus tx fees plus rent.");
  }

  protected override void QueueBlock(Chain chain, Block block)
  {
    if (!chain.BlocksQueued.TryAdd(block.Header.Height, block))
      return;

    TipLean = LeanModel.HandleEvent(NumberNodeLean, [TYPE_EVENT_BLOCK_BTOKEN, .. block.Header.Hash]);

    UpdateTipBlockchain(chain);
  }

  protected override void ChooseTipBlockchain()
  {
    if (IsLoading)
      return;

    if (FindChain(TipLean.hash, TipLean.height) is Chain chain)
      MoveTo(chain, chain.HeaderTip.GetHeaderAncestor(TipLean.height));

    ChainRoot.DropForksDeep(GetHeightBlockStoredOldest());

    Synchronizer.HandleTipUpdated();
  }

  internal byte[] Accept(byte[] hashHeader, int height)
  {
    if (!ResultsAccept.TryGetValue(hashHeader, out bool isAccepted) && FindChain(hashHeader, height) is Chain chain)
    {
      Header header = chain.HeaderTip.GetHeaderAncestor(height);

      MoveTo(chain, header);

      isAccepted = ChainRoot.HeaderTipBlockchain == header;
      ResultsAccept[hashHeader] = isAccepted;
    }

    return isAccepted ? hashHeader : null;
  }

  internal byte[] InstallAt(byte[] hashHeader, int height)
  {
    Synchronizer.Drop();

    if (FindChain(hashHeader, height) is Chain chain)
      Reorg(chain);

    ChainRoot.BlocksQueued.Clear();
    ChainRoot.DropBlocksQueuedOfForks();
    BlocksStored.DeleteAll();

    return hashHeader;
  }

  Chain FindChain(byte[] hashHeader, int height)
  {
    return ChainRoot.FindInTree(chain =>
      height >= chain.HeaderRoot.Height && chain.HeaderTip.GetHeaderAncestor(height)?.Hash.IsAllBytesEqual(hashHeader) == true
        ? chain : null);
  }

  void MoveTo(Chain chain, Header header)
  {
    Reorg(chain);
    RollBack(heightAfterRollBack: header.Height);
    InsertBlocksQueued(header.Height);
  }

  internal void StoreBlockAwaitingAnchor(Block block, int? lockTimeAnchor)
  {
    BsonDocument documentBlock = new()
    {
      [NAME_FIELD_ID] = block.Header.Hash,
      [NAME_FIELD_HEIGHT] = block.Header.Height,
      [NAME_FIELD_BLOCK_BYTES] = block.Buffer[..block.LengthDataPayload]
    };

    if (lockTimeAnchor.HasValue)
      documentBlock[NAME_FIELD_LOCK_TIME_ANCHOR] = lockTimeAnchor.Value;

    BlocksStoredAwaitingAnchor.Upsert(documentBlock);
  }
   
  internal override Dictionary<string, object> GetSnapshotState(int secondsAgeMax)
  {
    Dictionary<string, object> snapshotState = base.GetSnapshotState(secondsAgeMax);

    snapshotState["blocksAwaitingAnchor"] = BlocksStoredAwaitingAnchor.FindAll()
      .OrderBy(documentBlock => documentBlock[NAME_FIELD_HEIGHT].AsInt32)
      .Select(documentBlock => ParseHeaderAwaitingAnchor(documentBlock).GetSnapshotState())
      .ToList();

    return snapshotState;
  }

  internal List<Dictionary<string, object>> GetSnapshotTXPool(int countTXs)
  {
    return TXPool.GetTXsRanked().Take(countTXs).Select(t => t.GetSnapshotState()).ToList();
  }

  internal override Block GetBlockStoredParsed(byte[] hash)
  {
    if (BlocksStoredAwaitingAnchor.FindById(hash) is not BsonDocument documentBlock)
      return base.GetBlockStoredParsed(hash);

    if (!TryParseBlockStored(ParseHeaderAwaitingAnchor(documentBlock), documentBlock, out Block block))
      return null;

    return block;
  }

  Header ParseHeaderAwaitingAnchor(BsonDocument documentBlock)
  {
    int index = 0;
    Header header = Parser.ParseHeader(documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary, ref index);
    header.Height = documentBlock[NAME_FIELD_HEIGHT].AsInt32;

    return header;
  }

  void InsertBlockAwaitingAnchor(Header headerParent, BsonDocument bsonDocumentBlock)
  {
    if (!ChainRoot.TryGetHeaderPlaceholder(headerParent, out Header headerPlaceholder, out Chain chain))
      return;

    if (!TryParseBlockStored(headerPlaceholder, bsonDocumentBlock, out Block block))
      return;

    QueueBlock(chain, block);
  }

  protected override ILiteCollection<BsonDocument> GetBlocksLoaded()
  {
    return BlocksStored;
  }

  internal override Block GetBlock(byte[] hash)
  {
    if (!ChainRoot.TryGetHeader(hash, out Header header) || BlocksStored.FindById(header.Height) is not BsonDocument documentBlock)
      return null;

    return new Block(documentBlock[NAME_FIELD_BLOCK_BYTES].AsBinary)
    {
      Header = header
    };
  }

  protected override void ParseBlockStored(Block block, BsonDocument documentBlock)
  {
    Parser.ParseBlock(block, verifySignatures: false);
  }

  protected BsonDocument CreateDocumentBlockStored(Block block)
  {
    return new BsonDocument
    {
      [NAME_FIELD_ID] = block.Header.Height,
      [NAME_FIELD_BLOCK_BYTES] = block.Buffer[..block.LengthDataPayload]
    };
  }

  void HandleBlockParentInserted(Block blockParent)
  {
    bool hasAnchorWinner = blockParent.Header.AnchorsWinner.TryGetValue(IDToken, out TXOutputTokenAnchor anchor);
    BsonDocument documentBlockReferenced = hasAnchorWinner ? BlocksStoredAwaitingAnchor.FindById(anchor.HashBlockReferenced) : null;

    if (hasAnchorWinner)
    {
      Header headerPlaceholder = new HeaderBToken(
        headerHash: anchor.HashBlockReferenced,
        hashPrevious: anchor.HashBlockPreviousReferenced,
        merkleRootHash: new byte[Crypto.LENGTH_HASH256],
        hashAccounts: new byte[Crypto.LENGTH_HASH256],
        nonce: 0)
      {
        HeaderParent = blockParent.Header
      };

      ChainRoot.InsertHeaderPlaceholder(headerPlaceholder, GetHeightBlockStoredOldest());
    }

    ICollection<TXOutputTokenAnchor> anchors = blockParent.Header.AnchorsWinner.Values;

    TipLean = LeanModel.HandleEvent(NumberNodeLean, [
      TYPE_EVENT_BLOCK_BITCOIN,
      .. blockParent.Header.Hash,
      .. VarInt.GetBytes(anchors.Count),
      .. anchors.SelectMany(a => a.IDToken.Concat(a.HashBlockReferenced).Concat(a.HashBlockPreviousReferenced))]);

    if (IsLoading && hasAnchorWinner && ResultsAccept.GetValueOrDefault(anchor.HashBlockReferenced))
      TipLean = LeanModel.HandleEvent(NumberNodeLean, [TYPE_EVENT_BLOCK_BTOKEN, .. anchor.HashBlockReferenced]);

    if (documentBlockReferenced != null)
    {
      Console.WriteLine($"Own anchor won Bitcoin block {blockParent.Header.Height} for BToken block {anchor.HashBlockReferenced.ToHexString()}.");
      InsertBlockAwaitingAnchor(blockParent.Header, documentBlockReferenced);
    }

    UpdateTipBlockchain(ChainRoot);

    bool isBlockParentTip = blockParent.Header.HeaderNext == null;

    if (isBlockParentTip)
      BlocksStoredAwaitingAnchor.DeleteMany(
        Query.Between(NAME_FIELD_LOCK_TIME_ANCHOR, 0, blockParent.Header.Height - BITCOIN_REORG_MARGIN));
  }

  void RemoveHeaderPlaceholder(Block blockParent)
  {
    if (ChainRoot.TryGetHeaderPlaceholder(blockParent.Header, out Header headerPlaceholder, out Chain chain))
      RemoveHeader(chain, headerPlaceholder);

    TipLean = LeanModel.HandleEvent(NumberNodeLean, [TYPE_EVENT_ROLLBACK_BITCOIN, .. blockParent.Header.Hash]);

    UpdateTipBlockchain(ChainRoot);
  }

  void RemoveHeader(Chain chain, Header header)
  {
    if (chain == ChainRoot)
      RollBack(heightAfterRollBack: header.Height - 1);

    chain.CutOff(header);
  }

  int GetHeightTargetBlocksCompact()
  {
    return ChainRoot.FindChainTallest().HeaderTip.Height - COUNT_MAX_BLOCKS_STORED;
  }

  bool IsBehindWindowStored()
  {
    return ChainRoot.HeaderTipBlockchain.Height < GetHeightTargetBlocksCompact();
  }

  internal override Header FetchHeaderBlockMissingNext(Func<Header, bool> canSupplierDeliverBlock)
  {
    if (IsBehindWindowStored())
      return null;

    return base.FetchHeaderBlockMissingNext(canSupplierDeliverBlock);
  }

  internal Header FetchHeaderBlockCompactNext(Func<Header, bool> canSupplierDeliver)
  {
    if (!IsBehindWindowStored() || !canSupplierDeliver(ChainRoot.HeaderTipBlockchain))
      return null;

    return ChainRoot.HeaderTipBlockchain;
  }

  internal void InsertBlocksCompact(byte[] hashTip, List<(Header header, List<TXOutputTokenAnchor> anchors)> blocksCompact)
  {
    if (!ChainRoot.HeaderTipBlockchain.Hash.IsAllBytesEqual(hashTip))
      return;

    int heightTarget = GetHeightTargetBlocksCompact();

    foreach ((Header headerParsed, List<TXOutputTokenAnchor> anchors) in blocksCompact)
    {
      Header header = ChainRoot.HeaderTipBlockchain.HeaderNext;

      if (header == null || header.Height > heightTarget)
        break;

      if (!headerParsed.Hash.IsAllBytesEqual(header.Hash))
        throw new ProtocolException($"Compact block {headerParsed.Hash.ToHexString()} is not the anchored block {header.Hash.ToHexString()} at height {header.Height}.");

      if (!((HeaderBToken)headerParsed).HashAnchors.IsAllBytesEqual(ParserToken.ComputeHashAnchors(anchors)))
        throw new ProtocolException($"Anchors of compact block {header.Hash.ToHexString()} do not match its HashAnchors.");

      headerParsed.CopyTo(header);

      InsertBlockCompact(header, anchors);
    }

    UpdateTipBlockchain(ChainRoot);
  }
}
