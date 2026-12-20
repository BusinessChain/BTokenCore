namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenDeletion : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION = 5 + 2 * Crypto.LENGTH_HASH160;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_DELETION =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION - 2, (byte)'C', (byte)'T', (byte)'D'];

    internal byte[] IDCustomToken;
    internal byte[] IDAccountOrAtomicSwap;


    internal TXOutputCustomTokenDeletion()
    {
    }

    internal TXOutputCustomTokenDeletion(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_DELETION.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      IDAccountOrAtomicSwap = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
    }

    internal void Serialize()
    {
      Script = [.. PREFIX_CUSTOM_TOKEN_DELETION, .. IDCustomToken, .. IDAccountOrAtomicSwap];
    }
  }
}
