namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenMint : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_MINT = 5 + Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_MINT =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_MINT - 2, (byte)'C', (byte)'T', (byte)'M'];

    internal byte[] IDCustomToken;
    internal long Amount;


    internal TXOutputCustomTokenMint()
    {
    }

    internal TXOutputCustomTokenMint(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_MINT.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal override void Serialize()
    {
      Script = [
        .. PREFIX_CUSTOM_TOKEN_MINT,
        .. IDCustomToken,
        .. BitConverter.GetBytes(Amount)];
    }
  }
}
