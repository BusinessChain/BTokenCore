using System.Security.Cryptography;


namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  internal partial class TXBitcoin : TX
  {
    const byte SIGHASH_ALL = 0x01;

    internal List<TXInputBitcoin> Inputs = new();


    internal TXBitcoin()
    { }

    internal TXBitcoin(byte[] buffer, ref int index, bool isCoinbase)
    {
      int indexTxStart = index;

      index += 4; // Version

      int countInputs = VarInt.GetInt(buffer, ref index);

      if (countInputs == 0x00)
        throw new NotSupportedException("Segwit is not implemented.");

      for (int i = 0; i < countInputs; i++)
        Inputs.Add(new TXInputBitcoin(buffer, ref index));

      int indexTXOutputs = index;
      int countTXOutputs = VarInt.GetInt(buffer, ref index);

      for (int i = 0; i < countTXOutputs; i++)
      {
        TXOutputs.Add(ParseTXOutput(buffer, ref index));
      }

      LockTime = buffer.Read<int>(ref index);

      List<TXOutputSettlement> reservations = TXOutputs.OfType<TXOutputSettlement>().Where(s => !s.IsPayment).ToList();

      if (reservations.Count > 0)
      {
        byte[] iDAccountSigner = GetIDAccountSigner(buffer, buffer[indexTxStart..(indexTxStart + 4)], buffer[indexTXOutputs..index]);
        reservations.ForEach(r => r.IDAccountReceive = iDAccountSigner);
      }

      IndexBuffer = indexTxStart;
      CountBytes = index - indexTxStart;

      Hash = Crypto.ComputeHash256(buffer.AsSpan(indexTxStart, index - indexTxStart));
    }

    protected override TXOutput ParseScript(byte[] buffer, int indexScript, int lengthScript)
    {
      if (lengthScript == TXOutputSettlement.LENGTH_SCRIPT_RESERVATION && TXOutputSettlement.PREFIX_RESERVATION.IsAllBytesEqual(buffer, indexScript) ||
        lengthScript == TXOutputSettlement.LENGTH_SCRIPT_PAYMENT && TXOutputSettlement.PREFIX_PAYMENT.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputSettlement(buffer, ref indexScript);

      return base.ParseScript(buffer, indexScript, lengthScript);
    }


    internal override bool IsConflicting(TX tX)
    {
      return Inputs.Any(i => ((TXBitcoin)tX).Inputs.Any(j => j.IndexOutput == i.IndexOutput && j.TXIDOutput.IsAllBytesEqual(i.TXIDOutput)));
    }

    internal List<byte[]> GetIDsAccountInput()
    {
      return Inputs
        .Select(i => i.IndexScript + i.LengthScript)
        .Select(indexScriptEnd => Crypto.ComputeHash160(TXRaw[(indexScriptEnd - Crypto.LENGTH_KEY_PUBLIC_COMPRESSED)..indexScriptEnd]))
        .ToList();
    }

    byte[] GetIDAccountSigner(byte[] buffer, byte[] version, byte[] outputsAndLockTime)
    {
      byte[] script = buffer[Inputs[0].IndexScript..(Inputs[0].IndexScript + Inputs[0].LengthScript)];
      int indexKeyPublic = script.Length - Crypto.LENGTH_KEY_PUBLIC_COMPRESSED;

      if (indexKeyPublic < 3
        || script[0] != indexKeyPublic - 2
        || script[indexKeyPublic - 2] != SIGHASH_ALL
        || script[indexKeyPublic - 1] != Crypto.LENGTH_KEY_PUBLIC_COMPRESSED)
        return null;

      byte[] keyPublic = script[indexKeyPublic..];
      byte[] iDAccount = Crypto.ComputeHash160(keyPublic);
      byte[] message = CreateMessageSignature(version, 0, iDAccount, outputsAndLockTime);

      return Crypto.VerifySignature(message, 0, message.Length, keyPublic, script[1..(indexKeyPublic - 2)]) ? iDAccount : null;
    }

    internal void Serialize(Wallet wallet, List<byte[]> iDsAccountInput)
    {
      byte[] version = [0x02, 0x00, 0x00, 0x00];

      List<byte> outputsAndLockTime = new();
      SerializeTXOutputs(outputsAndLockTime);
      outputsAndLockTime.AddRange(BitConverter.GetBytes(LockTime));

      List<byte[]> scriptsInput = SignTX(version, outputsAndLockTime.ToArray(), wallet, iDsAccountInput);

      TXRaw = SerializeTXRaw(version, i => scriptsInput[i], outputsAndLockTime.ToArray());

      Hash = Crypto.ComputeHash256(TXRaw);
    }

    byte[] SerializeTXRaw(byte[] version, Func<int, byte[]> getScriptInput, byte[] outputsAndLockTime)
    {
      List<byte> tXRaw = [.. version, .. VarInt.GetBytes(Inputs.Count)];

      for (int i = 0; i < Inputs.Count; i++)
      {
        byte[] scriptInput = getScriptInput(i);

        tXRaw.AddRange(Inputs[i].TXIDOutput);
        tXRaw.AddRange(BitConverter.GetBytes(Inputs[i].IndexOutput));
        tXRaw.AddRange(VarInt.GetBytes(scriptInput.Length));
        tXRaw.AddRange(scriptInput);
        tXRaw.AddRange(BitConverter.GetBytes(Inputs[i].Sequence));
      }

      tXRaw.AddRange(outputsAndLockTime);

      return tXRaw.ToArray();
    }

    byte[] CreateMessageSignature(byte[] version, int indexInput, byte[] iDAccount, byte[] outputsAndLockTime)
    {
      byte[] scriptPublic = [.. TXOutputP2PKH.PREFIX_P2PKH, .. iDAccount, .. TXOutputP2PKH.POSTFIX_P2PKH];

      return SHA256.HashData([.. SerializeTXRaw(version, i => i == indexInput ? scriptPublic : [], outputsAndLockTime), SIGHASH_ALL, 0x00, 0x00, 0x00]);
    }

    List<byte[]> SignTX(byte[] version, byte[] outputsAndLockTime, Wallet wallet, List<byte[]> iDsAccountInput)
    {
      List<byte[]> scriptsInput = new();

      for (int i = 0; i < Inputs.Count; i++)
      {
        byte[] keyPublic = wallet.GetKeyPublic(iDsAccountInput[i]);
        byte[] signature = wallet.GetSignature(iDsAccountInput[i], CreateMessageSignature(version, i, iDsAccountInput[i], outputsAndLockTime));

        scriptsInput.Add([(byte)(signature.Length + 1), .. signature, SIGHASH_ALL, (byte)keyPublic.Length, .. keyPublic]);
      }

      return scriptsInput;
    }
  }
}