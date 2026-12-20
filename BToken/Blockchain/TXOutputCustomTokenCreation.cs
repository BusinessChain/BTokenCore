namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenCreation : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_CREATION = 5 + Issuance.LENGTH_ISSUANCE;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_CREATION =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_CREATION - 2, (byte)'C', (byte)'T', (byte)'C'];

    internal Issuance Issuance;


    internal TXOutputCustomTokenCreation()
    {
    }

    internal TXOutputCustomTokenCreation(byte[] buffer, ref int startIndex, byte[] iDAccount)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_CREATION.Length;

      Issuance = Issuance.Parse(iDAccount, buffer, ref startIndex);
    }

    internal void Serialize()
    {
      Script = [.. PREFIX_CUSTOM_TOKEN_CREATION, .. Issuance.GetBytes()];
    }
  }
}
