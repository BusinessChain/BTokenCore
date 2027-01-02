namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenAcceptance : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE = 5 + Crypto.LENGTH_HASH160 + 1;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_ACCEPTANCE =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE - 2, (byte)'C', (byte)'T', (byte)'A'];

    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE_OFFER = LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE + Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_ACCEPTANCE_OFFER =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE_OFFER - 2, (byte)'C', (byte)'T', (byte)'A'];

    internal byte[] IDCustomToken;
    internal bool IsRevocation;
    internal byte[] IDAccountOffering;
    internal long Amount;


    internal TXOutputCustomTokenAcceptance()
    {
    }

    internal TXOutputCustomTokenAcceptance(byte[] buffer, ref int startIndex, bool isOffer)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_ACCEPTANCE.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      byte byteRevocation = buffer.Read<byte>(ref startIndex);

      if (byteRevocation > 1)
        throw new ProtocolException($"Last byte {byteRevocation} of custom token acceptance output is neither 0 nor 1.");

      IsRevocation = byteRevocation == 1;

      if (!isOffer)
        return;

      IDAccountOffering = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal override void Serialize()
    {
      Script = [
        .. IDAccountOffering == null ? PREFIX_CUSTOM_TOKEN_ACCEPTANCE : PREFIX_CUSTOM_TOKEN_ACCEPTANCE_OFFER,
        .. IDCustomToken,
        .. BitConverter.GetBytes(IsRevocation)];

      if (IDAccountOffering != null)
        Script = [.. Script, .. IDAccountOffering, .. BitConverter.GetBytes(Amount)];
    }
  }
}
