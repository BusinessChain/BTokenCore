namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenAcceptance : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE = 5 + Crypto.LENGTH_HASH160 + 1;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_ACCEPTANCE =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE - 2, (byte)'C', (byte)'T', (byte)'A'];

    internal byte[] IDCustomToken;
    internal bool IsRevocation;


    internal TXOutputCustomTokenAcceptance()
    {
    }

    internal TXOutputCustomTokenAcceptance(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_ACCEPTANCE.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      byte byteRevocation = buffer.Read<byte>(ref startIndex);

      if (byteRevocation > 1)
        throw new ProtocolException($"Last byte {byteRevocation} of custom token acceptance output is neither 0 nor 1.");

      IsRevocation = byteRevocation == 1;
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_CUSTOM_TOKEN_ACCEPTANCE,
        .. IDCustomToken,
        .. BitConverter.GetBytes(IsRevocation)];
    }
  }
}
