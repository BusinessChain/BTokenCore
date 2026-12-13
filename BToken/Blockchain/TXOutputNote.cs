namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXOutputNote : TXOutput
  {
    internal const byte KIND_RESERVATION = 0;
    internal const byte KIND_EXPIRY = 1;
    internal const byte KIND_RELEASE = 2;
    internal const byte KIND_REFUND = 3;

    const int LENGTH_SCRIPT_EXPIRY = 6 + Crypto.LENGTH_HASH160;

    static readonly byte[] PREFIX_NOTE = [(byte)'N', (byte)'T', (byte)'E'];

    internal byte Kind;
    internal byte[] IDAtomicSwap;
    internal byte[] IDAccount;
    internal long Amount;


    internal TXOutputNote()
    {
    }

    internal TXOutputNote(byte[] buffer, ref int startIndex)
    {
      startIndex += 2 + PREFIX_NOTE.Length;

      Kind = buffer[startIndex++];
      IDAtomicSwap = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      if (Kind != KIND_EXPIRY)
        IDAccount = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

      if (IsCredit())
        Amount = buffer.Read<long>(ref startIndex);
    }

    internal bool IsCredit()
    {
      return Kind == KIND_RELEASE || Kind == KIND_REFUND;
    }

    static int GetLengthScript(byte kind)
    {
      return kind switch
      {
        KIND_EXPIRY => LENGTH_SCRIPT_EXPIRY,
        KIND_RESERVATION => LENGTH_SCRIPT_EXPIRY + Crypto.LENGTH_HASH160,
        KIND_RELEASE or KIND_REFUND => LENGTH_SCRIPT_EXPIRY + Crypto.LENGTH_HASH160 + sizeof(long),
        _ => 0
      };
    }

    internal static bool IsNote(byte[] buffer, int indexScript, int lengthScript)
    {
      return lengthScript >= LENGTH_SCRIPT_EXPIRY
        && buffer[indexScript] == 0x6A
        && buffer[indexScript + 1] == lengthScript - 2
        && PREFIX_NOTE.IsAllBytesEqual(buffer, indexScript + 2)
        && GetLengthScript(buffer[indexScript + 2 + PREFIX_NOTE.Length]) == lengthScript;
    }

    internal void Serialize()
    {
      int lengthScript = GetLengthScript(Kind);

      Script = [
        0x6A,
        (byte)(lengthScript - 2),
        .. PREFIX_NOTE,
        Kind,
        .. IDAtomicSwap,
        .. Kind != KIND_EXPIRY ? IDAccount : [],
        .. IsCredit() ? BitConverter.GetBytes(Amount) : []];
    }
  }
}
