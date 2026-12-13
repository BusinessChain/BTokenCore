namespace BTokenCore;

public abstract class TX
{
  internal byte[] Hash;

  internal int CountBytes;

  internal int IndexBuffer;

  internal long Fee;

  internal int LockTime;

  internal byte[] TXRaw;

  internal List<TXOutput> TXOutputs = new();


  protected TXOutput ParseTXOutput(byte[] buffer, ref int startIndex)
  {
    long value = buffer.Read<long>(ref startIndex);

    int lengthScript = VarInt.GetInt(buffer, ref startIndex);
    int indexScript = startIndex;
    startIndex += lengthScript;

    TXOutput tXOutput;

    if (lengthScript == TXOutputP2PKH.LENGTH_SCRIPT_P2PKH &&
      TXOutputP2PKH.PREFIX_P2PKH.IsAllBytesEqual(buffer, indexScript) &&
      TXOutputP2PKH.POSTFIX_P2PKH.IsAllBytesEqual(buffer, indexScript + TXOutputP2PKH.LENGTH_SCRIPT_P2PKH - TXOutputP2PKH.POSTFIX_P2PKH.Length))
    {
      tXOutput = new TXOutputP2PKH(buffer, indexScript);
    }
    else if (lengthScript == TXOutputTokenAnchor.LENGTH_SCRIPT_ANCHOR_TOKEN &&
      TXOutputTokenAnchor.PREFIX_ANCHOR_TOKEN.IsAllBytesEqual(buffer, indexScript))
    {
      tXOutput = new TXOutputTokenAnchor(buffer, ref indexScript);
    }
    else if (lengthScript == TXOutputAtomicSwap.LENGTH_SCRIPT_ATOMIC_SWAP &&
      TXOutputAtomicSwap.PREFIX_ATOMIC_SWAP.IsAllBytesEqual(buffer, indexScript))
    {
      tXOutput = new TXOutputAtomicSwap(buffer, ref indexScript);
    }
    else
      tXOutput = new TXOutput();

    tXOutput.Value = value;

    return tXOutput;
  }

  internal void SerializeTXOutputs(List<byte> tXRaw)
  {
    tXRaw.AddRange(VarInt.GetBytes(TXOutputs.Count));

    foreach (TXOutput output in TXOutputs)
    {
      tXRaw.AddRange(BitConverter.GetBytes(output.Value));
      tXRaw.AddRange(VarInt.GetBytes(output.Script.Length));
      tXRaw.AddRange(output.Script);
    }
  }

  internal double GetFeePerByte()
  {
    return (double)Fee / CountBytes;
  }

  internal long GetValueOutputs()
  {
    return TXOutputs.Sum(t => t.Value);
  }

  internal virtual Dictionary<string, object> GetSnapshotState()
  {
    return new Dictionary<string, object>
    {
      ["hash"] = Hash.ToHexString(),
      ["fee"] = Fee,
      ["lockTime"] = LockTime,
      ["outputs"] = TXOutputs.Select(o => o.GetSnapshotState()).ToList()
    };
  }
}
