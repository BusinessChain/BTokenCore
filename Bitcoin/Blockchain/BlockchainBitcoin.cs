using LiteDB;


namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  const int SIZE_BLOCK_MAX = 1 << 20; // 1 MB

  const long SIZE_BLOCK_VIRTUAL_MAX = 1_000_000;

  const long BLOCK_SUBSIDY_INITIAL = 5_000_000_000;
  const int PERIOD_HALVENING_BLOCK_SUBSIDY = 210_000;

  internal const string NAME_TOKEN = "Bitcoin";
  const int SECONDS_TIP_RECENT = 2 * 60 * 60;

  const int LENGTH_P2PKH_INPUT = 148;
  const int LENGTH_P2PKH_OUTPUT = 34;
  const int LENGTH_TX_OVERHEAD = 10;
  const int LENGTH_OUTPUT_OVERHEAD = 9;

  const long FEE_PER_BYTE_INCREMENTAL_RELAY = 1;

  const long VALUE_DUST_P2PKH = 546;

  const int COUNT_INPUTS_MAX = 252;


  internal BlockchainBitcoin(LiteDatabase liteDatabase, SemaphoreSlim semaphoreBlockchain)
    : base(NAME_TOKEN, liteDatabase, SIZE_BLOCK_MAX, new ParserBitcoin(), blockchainParent: null, semaphoreBlockchain)
  { }

  protected override Header CreateHeaderRoot()
  {
    HeaderBitcoin header = new(
       headerHash: "000000000000000000001e39df127cbab82a824ac43cfcdbf62e59f6a08b9f0b".ToBinary(),
       version: 0x2000e000,
       hashPrevious: "00000000000000000001438062096e4055a0de69e2a56a3b69d3be5a140974ea".ToBinary(),
       merkleRootHash: "933a6ea902765147f88538292bb11ef0afc77fe368c3fd1845aaf368c40cf4a8".ToBinary(),
       unixTimeSeconds: 1791011796,
       nBits: 386014960,
       nonce: 161796985);

    header.Height = 969696;

    return header;
  }

  protected override void InsertBlock(Block block)
  {
    long subsidy = BLOCK_SUBSIDY_INITIAL >> (block.Header.Height / PERIOD_HALVENING_BLOCK_SUBSIDY);

    block.Header.Fees = Math.Max(0, block.TXs[0].GetValueOutputs() - subsidy);
  }

  internal override bool IsTipRecent()
  {
    return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ((HeaderBitcoin)ChainRoot.HeaderTipBlockchain).UnixTimeSeconds < SECONDS_TIP_RECENT;
  }
}