namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenOffer : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_OFFER = 5 + 2 * Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_OFFER =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_OFFER - 2, (byte)'C', (byte)'T', (byte)'O'];

    internal byte[] IDCustomToken;
    internal byte[] IDAccount;
    internal long Amount;


    internal TXOutputCustomTokenOffer()
    {
    }

    internal TXOutputCustomTokenOffer(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_OFFER.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      IDAccount = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal override void Serialize()
    {
      Script = [
        .. PREFIX_CUSTOM_TOKEN_OFFER,
        .. IDCustomToken,
        .. IDAccount,
        .. BitConverter.GetBytes(Amount)];
    }
  }
}
