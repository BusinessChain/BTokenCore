using System.Text;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomTokenDeletion : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION = 5 + 2 * Crypto.LENGTH_HASH160;
    internal const int LENGTH_MAX_REASON = 80;
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION_MAX = LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION + 3 * LENGTH_MAX_REASON;

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN_DELETION =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION - 2, (byte)'C', (byte)'T', (byte)'D'];

    internal byte[] IDCustomToken;
    internal byte[] IDAccountOrAtomicSwap;
    internal string Reason;


    internal TXOutputCustomTokenDeletion()
    {
    }

    internal TXOutputCustomTokenDeletion(byte[] buffer, ref int startIndex, int lengthScript)
    {
      startIndex += PREFIX_CUSTOM_TOKEN_DELETION.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      IDAccountOrAtomicSwap = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      if (lengthScript > LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION)
        Reason = Encoding.UTF8.GetString(buffer.ReadBytes(ref startIndex, lengthScript - LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION));
    }

    internal override void Serialize()
    {
      Script = [.. PREFIX_CUSTOM_TOKEN_DELETION, .. IDCustomToken, .. IDAccountOrAtomicSwap, .. Encoding.UTF8.GetBytes(Reason ?? "")];
    }
  }
}
