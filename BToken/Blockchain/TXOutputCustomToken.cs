namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputCustomToken : TXOutput
  {
    internal const int LENGTH_SCRIPT_CUSTOM_TOKEN = 5 + 2 * Crypto.LENGTH_HASH160 + sizeof(long);

    internal static readonly byte[] PREFIX_CUSTOM_TOKEN =
      [0x6A, LENGTH_SCRIPT_CUSTOM_TOKEN - 2, (byte)'C', (byte)'T', (byte)'K'];

    internal byte[] IDCustomToken;
    internal byte[] IDAccount;
    internal long Amount;


    internal TXOutputCustomToken()
    {
    }

    internal TXOutputCustomToken(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_CUSTOM_TOKEN.Length;

      IDCustomToken = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      IDAccount = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal bool IsDestroying()
    {
      return IDAccount.IsAllBytesEqual(IDCustomToken);
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_CUSTOM_TOKEN,
        .. IDCustomToken,
        .. IDAccount,
        .. BitConverter.GetBytes(Amount)];
    }
  }
}
