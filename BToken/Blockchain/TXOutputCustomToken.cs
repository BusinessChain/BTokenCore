namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomToken : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN = 5 + 2 * Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN - 2, (byte)'C', (byte)'T', (byte)'K'];

    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED = 5 + Crypto.LENGTH_HASH160 + Crypto.LENGTH_KEY_PUBLIC_COMPRESSED + sizeof(long) + sizeof(int);
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED_MAX = LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED + Crypto.LENGTH_SIGNATURE_MAX;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_ACCEPTED =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED - 2, (byte)'C', (byte)'T', (byte)'K'];

    static readonly byte[] MARKER_ACCEPTANCE = [(byte)'A', (byte)'C', (byte)'C'];

    internal byte[] IDCustomToken;
    internal byte[] IDAccount;
    internal long Amount;
    internal byte[] KeyPublicReceive;
    internal int HeightDeadline;
    internal byte[] SignatureReceive;


    internal TXOutputCustomToken()
    {
    }

    internal TXOutputCustomToken(byte[] buffer, ref int startIndex, int lengthScript)
    {
      startIndex += PREFIX_CUSTOM_TOKEN.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      if (lengthScript == LENGTH_SCRIPT_CUSTOM_TOKEN)
      {
        IDAccount = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
        Amount = buffer.Read<long>(ref startIndex);
        return;
      }

      KeyPublicReceive = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_KEY_PUBLIC_COMPRESSED);
      IDAccount = Crypto.ComputeHash160(KeyPublicReceive);
      Amount = buffer.Read<long>(ref startIndex);
      HeightDeadline = buffer.Read<int>(ref startIndex);
      SignatureReceive = buffer.ReadBytes(ref startIndex, lengthScript - LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED);
    }

    internal static byte[] CreateMessageAcceptance(byte[] iDToken, byte[] iDCustomToken, int heightDeadline)
    {
      return [.. iDToken, .. MARKER_ACCEPTANCE, .. iDCustomToken, .. BitConverter.GetBytes(heightDeadline)];
    }

    internal bool IsAcceptanceValid(byte[] iDToken)
    {
      byte[] message = CreateMessageAcceptance(iDToken, IDCustomToken, HeightDeadline);

      return Crypto.VerifySignature(message, 0, message.Length, KeyPublicReceive, SignatureReceive);
    }

    internal override void Serialize()
    {
      Script = KeyPublicReceive == null
        ? [
          .. PREFIX_CUSTOM_TOKEN,
          .. IDCustomToken,
          .. IDAccount,
          .. BitConverter.GetBytes(Amount)]
        : [
          .. PREFIX_CUSTOM_TOKEN_ACCEPTED,
          .. IDCustomToken,
          .. KeyPublicReceive,
          .. BitConverter.GetBytes(Amount),
          .. BitConverter.GetBytes(HeightDeadline),
          .. SignatureReceive];
    }
  }
}
