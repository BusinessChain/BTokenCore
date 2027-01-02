using LiteDB;
using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal byte[] IDToken;

  internal const int SIZE_BLOCK_MAX = 1 << 20;

  const long COUNT_BYTES_MAX_POOL = 100 * SIZE_BLOCK_MAX;

  const long BLOCK_REWARD_INITIAL = 20_000_000_000;
  const int PERIOD_HALVENING_BLOCK_REWARD = 52500;
  const long SUPPLY_MAX = 2 * BLOCK_REWARD_INITIAL * PERIOD_HALVENING_BLOCK_REWARD;

  const int COUNT_BITS_INDEX_SEGMENT = 11;
  internal const string NAME_COLLECTION_BLOCKS = "blocks";
  internal const int COUNT_SEGMENTS = 1 << COUNT_BITS_INDEX_SEGMENT;
  const int COUNT_MAX_BLOCKS_STORED = COUNT_SEGMENTS + BITCOIN_REORG_MARGIN + TXOutputAtomicSwap.COUNT_BLOCKS_OPEN_MAX - 1;

  internal Blockchain BlockchainParent;

  protected DatabaseAccounts Accounts = new();
  internal DatabaseAtomicSwaps AtomicSwaps;
  protected SynchronizerAccounts Synchronizer;

  PoolTXBToken TXPool;

  protected ILiteCollection<BsonDocument> BlocksStored;

  Header HeaderBlockNewest;
  byte[] BlockNewest;

  internal record struct ItemWanted(Network.Inventory.InventoryType Type, Header Header, bool IsParentNewest);

  protected List<ItemWanted> ItemsWanted = new();
  internal event Action<List<ItemWanted>> OnItemsWantedChanged;

  internal Miner MinerBToken;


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

    BlocksStored = LiteDatabase.GetCollection<BsonDocument>(NAME_COLLECTION_BLOCKS);
    BlocksAwaitingInsertion.BlocksAwaitingAnchor = LiteDatabase.GetCollection<BsonDocument>("blocksAwaitingInsertion");

    TXPool = new PoolTXBToken(Accounts, COUNT_BYTES_MAX_POOL);
    Synchronizer = new SynchronizerAccounts(this);

    OnBlockInserted += TXPool.RemoveTXs;
    OnBlockRolledBack += block =>
    {
      if (!Synchronizer.IsAccountsAtTip())
        return;

      TXPool.ReturnTXs(block);
      AnnounceTransition(KIND_TXS_RETURNED, block.TXs.Skip(1).Select(t => t.Hash).ToList());
    };

    blockchainParent.OnBlockInserted += HandleBlockParentInserted;
    blockchainParent.OnBlockRolledBack += RemoveHeaderPlaceholder;

    OnUnlocking += UpdateItemsWanted;
    blockchainParent.OnUnlocking += UpdateItemsWanted;

    AtomicSwaps = new DatabaseAtomicSwaps(this);
    Accounts.Load(LiteDatabase, AtomicSwaps);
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

  internal TXBToken CreateTXBTokenUnsigned(byte[] keyPublic, long fee, List<TXOutput> tXOutputs)
  {
    if (!Synchronizer.IsAccountsAtTip())
      throw new ProtocolException("The accounts still synchronize, so no transaction can be created yet.");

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

  internal (byte[] iDAccount, Issuance issuance)? GetIssuanceByName(string name)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.LoadIssuanceNextByName(Issuance.CreateBytesName(name));
  }

  internal (byte[] iDAccount, Issuance issuance)? GetIssuanceByIDCustomToken(byte[] iDCustomToken)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.LoadIssuanceNextByIDCustomToken(iDCustomToken);
  }

  internal Account GetAccountPending(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return TXPool.LoadAccountPending(iDAccount) ?? new Account { ID = iDAccount };
  }

  internal (long rentCharged, int heightSweepNext, long rentSweepNext)? GetRent(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.GetRent(iDAccount);
  }

  internal decimal? GetCirculation(byte[] iDCustomToken)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.GetCirculation(iDCustomToken);
  }

  internal List<(byte[] iDAccount, byte[] iDCustomToken, long amount)> GetOffersReceived(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.LoadOffersReceived(iDAccount);
  }

  internal (List<(int height, byte[] iDAccount, long amount)> accountsExpired, int heightCompleteFrom)? GetAccountsExpired(byte[] iDCustomToken)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.LoadAccountsExpired(iDCustomToken);
  }

  internal List<Deletion> GetDeletions(byte[] iDAccount)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return Accounts.Deletions.LoadDeletions(iDAccount);
  }

  internal long GetValueIncomingPending(byte[] iDAccount)
  {
    return TXPool.GetValueIncomingPending(iDAccount);
  }

  internal bool IsAccountsAtTip()
  {
    return Synchronizer.IsAccountsAtTip();
  }

  internal bool IsSynced()
  {
    return BlockchainParent.IsBlockTipAtHeaderTip()
      && BlockchainParent.IsTipRecent()
      && ChainRoot.HeaderTipBlockchain.Height >= ChainRoot.FindChainTallest().HeaderTip.Height - 1
      && IsAccountsAtTip();
  }

  internal List<TXBToken> GetTXsPending(byte[] iDAccount)
  {
    return TXPool.GetTXsPending(iDAccount);
  }

  internal long? GetValuePaidPending(byte[] iDAccountSource, byte[] iDAccountPaid)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return null;

    return TXPool.GetValuePaidPending(iDAccountSource, iDAccountPaid);
  }

  internal bool CanReceive(byte[] iDAccount)
  {
    return TXPool.CanReceive(iDAccount);
  }

  protected override void InsertBlock(Block block)
  {
    BlocksAwaitingInsertion.BlocksAwaitingAnchor.Delete(block.Header.Hash);

    BlocksStored.Upsert(CreateDocumentBlockStored(block));

    HeaderBlockNewest = block.Header;
    BlockNewest = block.Buffer[..block.LengthDataPayload];

    if (!Synchronizer.IsAccountsAtTip())
      return;

    int heightPrune = block.Header.Height - COUNT_MAX_BLOCKS_STORED + 1;

    BlocksStored.DeleteMany(Query.LT(NAME_FIELD_ID, heightPrune));
    BlocksAwaitingInsertion.BlocksAwaitingAnchor.DeleteMany(Query.And(
      Query.LT(NAME_FIELD_HEIGHT, heightPrune),
      Query.EQ(PoolBlocksAwaitingInsertion.NAME_FIELD_KIND, PoolBlocksAwaitingInsertion.KIND_ROLLED_BACK)));

    Accounts.InsertBlock(block);
  }

  protected override void RollBackBlock(Block block)
  {
    BlocksAwaitingInsertion.BlocksAwaitingAnchor.Upsert(PoolBlocksAwaitingInsertion.CreateDocumentBlockAwaitingAnchor(block, PoolBlocksAwaitingInsertion.KIND_ROLLED_BACK));

    Synchronizer.RollBack(block.Header);

    BlocksStored.Delete(block.Header.Height);
  }

  internal byte[] GetSegmentSweptByBlock(byte[] hashBlock)
  {
    return Synchronizer.GetSegmentSweptByBlock(hashBlock);
  }

  internal byte[] GetBlockNewest(byte[] hash)
  {
    if (HeaderBlockNewest != ChainRoot.HeaderTipBlockchain || !HeaderBlockNewest.Hash.IsAllBytesEqual(hash))
      return null;

    return BlockNewest;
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

  protected void UpdateItemsWanted()
  {
    List<ItemWanted> itemsWanted = new();

    if (IsBehindWindowStored())
      itemsWanted.Add(new(Network.Inventory.InventoryType.MSG_BLOCKS_COMPACT, ChainRoot.HeaderTipBlockchain, false));
    else
    {
      List<Header> headersBlockMissing = new();

      ChainRoot.FindInTree<Chain>(chain =>
      {
        if (chain.HeaderTip.WorkAccumulated > ChainRoot.HeaderTipBlockchain.WorkAccumulated)
        {
          int heightTarget = chain.HeaderTip.Height;
          Chain chainBlockMissing = chain.FindChainBlockMissingNext(ref heightTarget);

          headersBlockMissing.AddRange(chainBlockMissing.GetHeadersBlockMissing(heightTarget));
        }

        return null;
      });

      itemsWanted.AddRange(headersBlockMissing.Distinct().Select(h => new ItemWanted(Network.Inventory.InventoryType.MSG_BLOCK, h, h.IsParentNewest())));
    }

    itemsWanted.AddRange(Synchronizer.EnumerateHeadersSegmentWanted().Select(h => new ItemWanted(Network.Inventory.InventoryType.MSG_SEGMENT_SWEEP, h, false)));

    if (itemsWanted.SequenceEqual(ItemsWanted))
      return;

    ItemsWanted = itemsWanted;
    OnItemsWantedChanged?.Invoke(itemsWanted);
  }

  internal bool? JudgeItem(Network.Inventory.InventoryType type, Header header, byte[] buffer)
  {
    if (!ItemsWanted.Any(i => i.Type == type && i.Header == header))
      return null;

    if (type == Network.Inventory.InventoryType.MSG_SEGMENT_SWEEP)
    {
      if (!SHA256.HashData(buffer).IsAllBytesEqual(((HeaderBToken)header).HashAccounts))
        return false;

      Synchronizer.InsertSegment(header, buffer);
      return true;
    }

    try
    {
      QueueBlockReceived(FindChainBlockMissing(header), new Block(buffer) { Header = header });
      return true;
    }
    catch (ProtocolException)
    {
      return false;
    }
  }

  internal void AddTX(TX tX, string iPPeerRelaying)
  {
    if (!Synchronizer.IsAccountsAtTip())
      throw new ProtocolException($"TX {tX.Hash.ToHexString()} cannot be verified without account database.");

    TXPool.AddTX(tX, iPPeerRelaying);
  }

  internal override void Load()
  {
    LoadTree();

    Synchronizer.Load();

    BlockchainParent.Load();
    RollBackUnanchored();

    AnnounceBlocksLoaded();

    ResyncWhenBehindWindowStored();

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
    if (TXPool.TXsByHash.TryGetValue(hash, out (TXBToken tX, int sequenceNumberTX, string iPPeerRelaying) tXsByHashItem))
      return tXsByHashItem.tX;

    return null;
  }

  internal bool IsTXInPool(byte[] hash)
  {
    return TXPool.TXsByHash.ContainsKey(hash);
  }

  internal List<byte[]> GetHashesTXToRequest(List<byte[]> hashes)
  {
    if (!Synchronizer.IsAccountsAtTip())
      return new();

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

  internal double GetFeePerByteBlockNext()
  {
    return TXPool.GetFeePerByteBlockNext();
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

  protected override void HandleTipUpdated()
  {
    Synchronizer.HandleTipUpdated();
  }

  internal override Block GetBlockStoredParsed(byte[] hash)
  {
    return BlocksAwaitingInsertion.FindBlockAwaitingAnchor(hash) ?? base.GetBlockStoredParsed(hash);
  }

  void InsertBlockAwaitingAnchor(Header headerParent, Block block)
  {
    if (!ChainRoot.TryGetHeaderPlaceholder(headerParent, out Header headerPlaceholder, out Chain chain)
      || !block.Header.HashPrevious.IsAllBytesEqual(headerPlaceholder.HashPrevious))
      return;

    block.Header.CopyTo(headerPlaceholder);
    block.Header = headerPlaceholder;

    if (chain.BlocksQueued.TryAdd(headerPlaceholder.Height, block))
      UpdateTipBlockchain(chain);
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
    if (blockParent.Header.AnchorsWinner.TryGetValue(IDToken, out TXOutputTokenAnchor anchor))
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

      if (BlocksAwaitingInsertion.FindBlockAwaitingAnchor(anchor.HashBlockReferenced) is Block blockReferenced)
      {
        Console.WriteLine($"Own anchor won Bitcoin block {blockParent.Header.Height} for BToken block {anchor.HashBlockReferenced.ToHexString()}.");
        InsertBlockAwaitingAnchor(blockParent.Header, blockReferenced);
      }
    }

    ResyncWhenBehindWindowStored();

    bool isBlockParentTip = blockParent.Header.HeaderNext == null;

    if (isBlockParentTip)
      MinerBToken?.PruneBlocksMinedAwaitingAnchor(blockParent.Header.Height);
  }

  void RemoveHeaderPlaceholder(Block blockParent)
  {
    if (!ChainRoot.TryGetHeaderPlaceholder(blockParent.Header, out Header headerPlaceholder, out Chain chain))
      return;

    AnnounceTransition(KIND_BLOCK_ANCHOR_LOST, [headerPlaceholder.Hash, blockParent.Header.Hash]);

    RemoveHeader(chain, headerPlaceholder);
  }

  void RemoveHeader(Chain chain, Header header)
  {
    if (chain == ChainRoot)
      RollBack(heightAfterRollBack: header.Height - 1);

    chain.CutOff(header);

    UpdateTipBlockchain(ChainRoot);
  }

  int GetHeightTargetBlocksCompact()
  {
    return ChainRoot.FindChainTallest().HeaderTip.Height - COUNT_MAX_BLOCKS_STORED;
  }

  bool IsBehindWindowStored()
  {
    return ChainRoot.HeaderTipBlockchain.Height < GetHeightTargetBlocksCompact();
  }

  void ResyncWhenBehindWindowStored()
  {
    if (!IsBehindWindowStored())
      return;

    Synchronizer.Drop();

    Reorg(ChainRoot.FindChainTallest());

    ChainRoot.DropBlocksQueuedOfForks();
    BlocksStored.DeleteAll();

    UpdateTipBlockchain(ChainRoot);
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
