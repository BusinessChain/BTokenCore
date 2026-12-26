namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  internal class TXInputBitcoin
  {
    internal byte[] TXIDOutput;
    internal int IndexOutput;
    internal int Sequence;
    internal int IndexScript;
    internal int LengthScript;


    internal TXInputBitcoin()
    { }

    internal TXInputBitcoin(byte[] buffer, ref int index)
    {
      TXIDOutput = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH256);

      IndexOutput = buffer.Read<int>(ref index);

      LengthScript = VarInt.GetInt(buffer, ref index);
      IndexScript = index;
      index += LengthScript;

      Sequence = buffer.Read<int>(ref index);
    }
  }
}
