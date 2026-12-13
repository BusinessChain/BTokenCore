namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputNote : TXOutput
  {
    internal const byte KIND_RELEASE = 2;
    internal const byte KIND_REFUND = 3;

    const int LENGTH_SCRIPT_NOTE = 6 + Crypto.LENGTH_HASH160 + Crypto.LENGTH_HASH160 + sizeof(long);

    static readonly byte[] PREFIX_NOTE = [0x6A, LENGTH_SCRIPT_NOTE - 2, (byte)'N', (byte)'T', (byte)'E'];

    internal byte Kind;
    internal byte[] IDAtomicSwap;
    internal byte[] IDAccount;
    internal long Amount;


    internal TXOutputNote()
    {
    }

    internal TXOutputNote(byte[] buffer, ref int startIndex)
    {
      startIndex += PREFIX_NOTE.Length;

      Kind = buffer[startIndex++];
      IDAtomicSwap = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      IDAccount = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
      Amount = buffer.Read<long>(ref startIndex);
    }

    internal static bool IsNote(byte[] buffer, int indexScript, int lengthScript)
    {
      return lengthScript == LENGTH_SCRIPT_NOTE
        && PREFIX_NOTE.IsAllBytesEqual(buffer, indexScript)
        && buffer[indexScript + PREFIX_NOTE.Length] is KIND_RELEASE or KIND_REFUND;
    }

    internal void Serialize()
    {
      Script = [
        .. PREFIX_NOTE,
        Kind,
        .. IDAtomicSwap,
        .. IDAccount,
        .. BitConverter.GetBytes(Amount)];
    }
  }
}
