namespace BTokenCore;


public partial class TXOutputSettlement : TXOutput
{
  internal const int LENGTH_SCRIPT_SETTLEMENT = 5 + 2 * Crypto.LENGTH_HASH160;

  internal static readonly byte[] PREFIX_RESERVATION =
    [0x6A, LENGTH_SCRIPT_SETTLEMENT - 2, (byte)'R', (byte)'S', (byte)'V'];

  internal static readonly byte[] PREFIX_PAYMENT =
    [0x6A, LENGTH_SCRIPT_SETTLEMENT - 2, (byte)'P', (byte)'A', (byte)'Y'];

  internal byte[] IDAtomicSwap;
  internal byte[] IDAccountReceive;
  internal bool IsPayment;

  internal List<TXOutputP2PKH> OutputsPaid = new();


  internal TXOutputSettlement()
  {
  }

  internal TXOutputSettlement(byte[] buffer, ref int startIndex)
  {
    IsPayment = PREFIX_PAYMENT.IsAllBytesEqual(buffer, startIndex);

    startIndex += PREFIX_PAYMENT.Length;

    IDAtomicSwap = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);

    IDAccountReceive = buffer.ReadBytes(ref startIndex, Crypto.LENGTH_HASH160);
  }

  internal void Serialize()
  {
    Script = [.. IsPayment ? PREFIX_PAYMENT : PREFIX_RESERVATION, .. IDAtomicSwap, .. IDAccountReceive];
  }
}
