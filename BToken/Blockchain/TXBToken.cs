namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class TXBToken : TX
  {
    internal const int LENGTH_TX_COINBASE = Crypto.LENGTH_KEY_PUBLIC_COMPRESSED
      + sizeof(int) + sizeof(int) + sizeof(long)
      + 1 + sizeof(long) + 1 + TXOutputP2PKH.LENGTH_SCRIPT_P2PKH
      + sizeof(int);

    /// <summary>
    /// The PublicKey specifies from which account the funds are sourced.
    /// </summary>
    internal byte[] KeyPublic = new byte[Crypto.LENGTH_KEY_PUBLIC_COMPRESSED];

    /// <summary>
    /// IDAccountSource is derived from the PublicKey and is used to address the account in the database.
    /// </summary>
    internal byte[] IDAccountSource;

    /// <summary>
    /// In order for the transaction to be valid, the nonce must be equal to the nonce of the 
    /// account source.
    /// </summary>
    internal int Nonce;

    /// <summary>
    /// This has to match the block height at which the account source was created.
    /// It is in a sense an extension of the nonce.
    /// </summary>
    internal int HeightAccountCreated;


    internal TXBToken()
    { }

    internal TXBToken(byte[] buffer, ref int index, bool isCoinbase, bool verifySignatures, byte[] iDToken)
    {
      int indexTxStart = index;

      KeyPublic = buffer.ReadBytes(ref index, Crypto.LENGTH_KEY_PUBLIC_COMPRESSED);

      IDAccountSource = Crypto.ComputeHash160(KeyPublic);

      HeightAccountCreated = buffer.Read<int>(ref index);

      Nonce = buffer.Read<int>(ref index);

      Fee = buffer.Read<long>(ref index);

      if (Fee < 0 || Fee > SUPPLY_MAX)
        throw new ProtocolException($"Fee {Fee} of TX out of range.");

      long valueTX = Fee;

      HashSet<byte[]> iDsCustomToken = new(new EqualityComparerByteArray());

      int countOutputs = VarInt.GetInt(buffer, ref index);

      for (int i = 0; i < countOutputs; i++)
      {
        TXOutput tXOutput = ParseTXOutput(buffer, ref index);

        if (tXOutput.GetType() == typeof(TXOutput))
          throw new ProtocolException("TX output script is neither P2PKH nor token anchor nor atomic swap nor custom token nor custom token offer nor custom token acceptance nor custom token deletion nor custom token creation nor custom token mint.");

        if (tXOutput is TXOutputTokenAnchor && tXOutput.Value != 0)
          throw new ProtocolException("Value of token anchor output not zero.");

        if (tXOutput.Value < 0 || tXOutput.Value > SUPPLY_MAX - valueTX)
          throw new ProtocolException($"Value {tXOutput.Value} of TX output out of range.");

        valueTX += tXOutput.Value;

        if (tXOutput is TXOutputAtomicSwap tXOutputAtomicSwap)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a atomic swap output.");

          if (tXOutputAtomicSwap.IDCustomToken != null && tXOutputAtomicSwap.Value != 0)
            throw new ProtocolException("Value of atomic swap output of a custom token not zero.");

          if (tXOutputAtomicSwap.IDCustomToken != null && tXOutputAtomicSwap.Amount <= 0)
            throw new ProtocolException($"Amount {tXOutputAtomicSwap.Amount} of atomic swap output of a custom token not above zero.");

          if (tXOutputAtomicSwap.IDCustomToken == null && tXOutputAtomicSwap.Value <= 0)
            throw new ProtocolException($"Value {tXOutputAtomicSwap.Value} of atomic swap output not above zero.");

          if (tXOutputAtomicSwap.AmountBitcoin <= 0)
            throw new ProtocolException($"AmountBitcoin {tXOutputAtomicSwap.AmountBitcoin} of atomic swap output not above zero.");

          if (tXOutputAtomicSwap.CountBlocksReservationExpires < 1 || tXOutputAtomicSwap.CountBlocksReservationExpires > TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES_MAX)
            throw new ProtocolException($"CountBlocksReservationExpires {tXOutputAtomicSwap.CountBlocksReservationExpires} of atomic swap output out of range.");

          if (tXOutputAtomicSwap.CountBlocksRefund < TXOutputAtomicSwap.COUNT_BLOCKS_REFUND_MIN || tXOutputAtomicSwap.CountBlocksRefund > TXOutputAtomicSwap.COUNT_BLOCKS_REFUND_MAX)
            throw new ProtocolException($"CountBlocksRefund {tXOutputAtomicSwap.CountBlocksRefund} of atomic swap output out of range.");
        }

        if (tXOutput is TXOutputCustomToken tXOutputCustomToken)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token output.");

          if (tXOutputCustomToken.Value != 0)
            throw new ProtocolException("Value of custom token output not zero.");

          if (tXOutputCustomToken.Amount <= 0)
            throw new ProtocolException($"Amount {tXOutputCustomToken.Amount} of custom token output not above zero.");

          if (tXOutputCustomToken.IDAccount.IsAllBytesEqual(IDAccountSource))
            throw new ProtocolException("Custom token output sends to the source account.");
        }

        if (tXOutput is TXOutputCustomTokenOffer tXOutputCustomTokenOffer)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token offer output.");

          if (tXOutputCustomTokenOffer.Value != 0)
            throw new ProtocolException("Value of custom token offer output not zero.");

          if (tXOutputCustomTokenOffer.Amount < 0)
            throw new ProtocolException($"Amount {tXOutputCustomTokenOffer.Amount} of custom token offer output negative.");

          if (tXOutputCustomTokenOffer.IDAccount.IsAllBytesEqual(IDAccountSource))
            throw new ProtocolException("Custom token offer output names the source account.");
        }

        if (tXOutput is TXOutputCustomTokenMint tXOutputCustomTokenMint)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token mint output.");

          if (tXOutputCustomTokenMint.Value != 0)
            throw new ProtocolException("Value of custom token mint output not zero.");

          if (tXOutputCustomTokenMint.Amount <= 0)
            throw new ProtocolException($"Amount {tXOutputCustomTokenMint.Amount} of custom token mint output not above zero.");
        }

        if (tXOutput is TXOutputCustomTokenAcceptance tXOutputCustomTokenAcceptance)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token acceptance output.");

          if (tXOutputCustomTokenAcceptance.Value != 0)
            throw new ProtocolException("Value of custom token acceptance output not zero.");

          if (tXOutputCustomTokenAcceptance.IDAccountOffering != null)
          {
            if (tXOutputCustomTokenAcceptance.IsRevocation)
              throw new ProtocolException("Custom token acceptance output both accepts an offer and revokes.");

            if (tXOutputCustomTokenAcceptance.Amount <= 0)
              throw new ProtocolException($"Amount {tXOutputCustomTokenAcceptance.Amount} of custom token acceptance output not above zero.");

            if (tXOutputCustomTokenAcceptance.IDAccountOffering.IsAllBytesEqual(IDAccountSource))
              throw new ProtocolException("Custom token acceptance output accepts an offer of the source account.");
          }

          if (!iDsCustomToken.Add(tXOutputCustomTokenAcceptance.IDCustomToken))
            throw new ProtocolException($"TX names custom token {tXOutputCustomTokenAcceptance.IDCustomToken.EncodeIDCustomToken()} in two acceptance or creation outputs.");
        }

        if (tXOutput is TXOutputCustomTokenCreation tXOutputCustomTokenCreation)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token creation output.");

          if (tXOutputCustomTokenCreation.Value != 0)
            throw new ProtocolException("Value of custom token creation output not zero.");

          if (GetIssuanceCreated() != null)
            throw new ProtocolException("TX creates more than one custom token.");

          if (!iDsCustomToken.Add(tXOutputCustomTokenCreation.Issuance.IDCustomToken))
            throw new ProtocolException($"TX names custom token {tXOutputCustomTokenCreation.Issuance.IDCustomToken.EncodeIDCustomToken()} in two acceptance or creation outputs.");
        }

        if (tXOutput is TXOutputCustomTokenDeletion tXOutputCustomTokenDeletion)
        {
          if (isCoinbase)
            throw new ProtocolException("Coinbase contains a custom token deletion output.");

          if (tXOutput.Value != 0)
            throw new ProtocolException("Value of custom token deletion output not zero.");

          if (tXOutputCustomTokenDeletion.IDAccountOrAtomicSwap.IsAllBytesEqual(IDAccountSource))
            throw new ProtocolException("Custom token deletion output names the source account.");
        }

        if (IsTransferCustomToken(tXOutput) && TXOutputs.Any(IsTransferCustomToken))
          throw new ProtocolException("TX moves custom tokens more than once.");

        TXOutputs.Add(tXOutput);
      }

      LockTime = buffer.Read<int>(ref index);

      Hash = Crypto.ComputeHash256(buffer.AsSpan(indexTxStart, index - indexTxStart));

      for (int i = 0; i < TXOutputs.Count; i += 1)
        if (TXOutputs[i] is TXOutputAtomicSwap tXOutputAtomicSwap)
          tXOutputAtomicSwap.ID = Crypto.ComputeHash160([.. iDToken, .. Hash, .. BitConverter.GetBytes(i)]);

      if (!isCoinbase)
      {
        int lengthMessage = index - indexTxStart;

        int lengthSig = buffer[index++];
        byte[] signature = buffer.ReadBytes(ref index, lengthSig);

        if (verifySignatures)
        {
          byte[] message = [.. iDToken, .. buffer.AsSpan(indexTxStart, lengthMessage)];

          if (!Crypto.VerifySignature(message, 0, message.Length, KeyPublic, signature))
            throw new ProtocolException($"TX {this} contains invalid signature.");

          if (GetOutputCustomToken() is TXOutputCustomToken { KeyPublicReceive: not null } tXOutputAccepted && !tXOutputAccepted.IsAcceptanceValid(iDToken))
            throw new ProtocolException($"TX {Hash.ToHexString()} contains an acceptance with an invalid signature of the receiver {tXOutputAccepted.IDAccount.BinaryToBase58Check()}.");
        }
      }

      CountBytes = index - indexTxStart;

      TXRaw = buffer[indexTxStart..index];
    }

    protected override TXOutput ParseScript(byte[] buffer, int indexScript, int lengthScript)
    {
      if (lengthScript == TXOutputAtomicSwap.LENGTH_SCRIPT_ATOMIC_SWAP &&
        TXOutputAtomicSwap.PREFIX_ATOMIC_SWAP.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputAtomicSwap(buffer, ref indexScript, isCustomToken: false);

      if (lengthScript == TXOutputAtomicSwap.LENGTH_SCRIPT_ATOMIC_SWAP_CUSTOM_TOKEN &&
        TXOutputAtomicSwap.PREFIX_ATOMIC_SWAP_CUSTOM_TOKEN.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputAtomicSwap(buffer, ref indexScript, isCustomToken: true);

      if (lengthScript == TXOutputCustomToken.LENGTH_SCRIPT_CUSTOM_TOKEN &&
        TXOutputCustomToken.PREFIX_CUSTOM_TOKEN.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomToken(buffer, ref indexScript, lengthScript);

      if (lengthScript >= TXOutputCustomToken.LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED &&
        lengthScript <= TXOutputCustomToken.LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTED_MAX &&
        TXOutputCustomToken.PREFIX_CUSTOM_TOKEN_ACCEPTED.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomToken(buffer, ref indexScript, lengthScript);

      if (lengthScript == TXOutputCustomTokenAcceptance.LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE &&
        TXOutputCustomTokenAcceptance.PREFIX_CUSTOM_TOKEN_ACCEPTANCE.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenAcceptance(buffer, ref indexScript, isOffer: false);

      if (lengthScript == TXOutputCustomTokenAcceptance.LENGTH_SCRIPT_CUSTOM_TOKEN_ACCEPTANCE_OFFER &&
        TXOutputCustomTokenAcceptance.PREFIX_CUSTOM_TOKEN_ACCEPTANCE_OFFER.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenAcceptance(buffer, ref indexScript, isOffer: true);

      if (lengthScript == TXOutputCustomTokenOffer.LENGTH_SCRIPT_CUSTOM_TOKEN_OFFER &&
        TXOutputCustomTokenOffer.PREFIX_CUSTOM_TOKEN_OFFER.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenOffer(buffer, ref indexScript);

      if (lengthScript == TXOutputCustomTokenMint.LENGTH_SCRIPT_CUSTOM_TOKEN_MINT &&
        TXOutputCustomTokenMint.PREFIX_CUSTOM_TOKEN_MINT.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenMint(buffer, ref indexScript);

      if (lengthScript >= TXOutputCustomTokenDeletion.LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION &&
        lengthScript <= TXOutputCustomTokenDeletion.LENGTH_SCRIPT_CUSTOM_TOKEN_DELETION_MAX &&
        TXOutputCustomTokenDeletion.PREFIX_CUSTOM_TOKEN_DELETION.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenDeletion(buffer, ref indexScript, lengthScript);

      if (lengthScript >= TXOutputCustomTokenCreation.LENGTH_SCRIPT_CUSTOM_TOKEN_CREATION &&
        lengthScript <= TXOutputCustomTokenCreation.LENGTH_SCRIPT_CUSTOM_TOKEN_CREATION_MAX &&
        TXOutputCustomTokenCreation.PREFIX_CUSTOM_TOKEN_CREATION.IsAllBytesEqual(buffer, indexScript))
        return new TXOutputCustomTokenCreation(buffer, ref indexScript, lengthScript, IDAccountSource);

      return base.ParseScript(buffer, indexScript, lengthScript);
    }

    static bool IsTransferCustomToken(TXOutput tXOutput)
    {
      return tXOutput is TXOutputCustomToken or TXOutputCustomTokenOffer or TXOutputAtomicSwap { IDCustomToken: not null };
    }

    internal TXOutputCustomTokenOffer GetOutputCustomTokenOffer()
    {
      return TXOutputs.OfType<TXOutputCustomTokenOffer>().FirstOrDefault();
    }

    internal IEnumerable<TXOutputCustomTokenAcceptance> EnumerateAcceptancesOffer()
    {
      return TXOutputs.OfType<TXOutputCustomTokenAcceptance>().Where(o => o.IDAccountOffering != null);
    }

    internal TXOutputCustomToken GetOutputCustomToken()
    {
      return TXOutputs.OfType<TXOutputCustomToken>().FirstOrDefault();
    }

    internal Issuance GetIssuanceCreated()
    {
      return TXOutputs.OfType<TXOutputCustomTokenCreation>().FirstOrDefault()?.Issuance;
    }

    internal (byte[] iDCustomToken, long amount)? GetCustomTokenMoved()
    {
      foreach (TXOutput tXOutput in TXOutputs)
        if (tXOutput is TXOutputCustomToken tXOutputCustomToken)
          return (tXOutputCustomToken.IDCustomToken, tXOutputCustomToken.Amount);
        else if (tXOutput is TXOutputAtomicSwap { IDCustomToken: not null } tXOutputAtomicSwap)
          return (tXOutputAtomicSwap.IDCustomToken, tXOutputAtomicSwap.Amount);
        else if (tXOutput is TXOutputCustomTokenOffer { Amount: > 0 } tXOutputCustomTokenOffer)
          return (tXOutputCustomTokenOffer.IDCustomToken, tXOutputCustomTokenOffer.Amount);

      return null;
    }

    internal IEnumerable<byte[]> EnumerateIDsAccount()
    {
      yield return IDAccountSource;

      foreach (TXOutput tXOutput in TXOutputs)
        if (tXOutput is TXOutputP2PKH tXOutputP2PKH)
          yield return tXOutputP2PKH.IDAccount;
        else if (tXOutput is TXOutputCustomToken tXOutputCustomToken)
          yield return tXOutputCustomToken.IDAccount;
        else if (tXOutput is TXOutputCustomTokenOffer tXOutputCustomTokenOffer)
          yield return tXOutputCustomTokenOffer.IDAccount;
        else if (tXOutput is TXOutputCustomTokenAcceptance { IDAccountOffering: not null } tXOutputCustomTokenAcceptance)
          yield return tXOutputCustomTokenAcceptance.IDAccountOffering;
        else if (tXOutput is TXOutputCustomTokenDeletion tXOutputCustomTokenDeletion)
          yield return tXOutputCustomTokenDeletion.IDAccountOrAtomicSwap;
    }

    internal bool IsHeightValid(int heightBlock)
    {
      return (!TXOutputs.Any(o => o is TXOutputTokenAnchor) || LockTime == heightBlock - 1)
        && (GetOutputCustomToken() is not TXOutputCustomToken { KeyPublicReceive: not null } tXOutput || heightBlock <= tXOutput.HeightDeadline);
    }

    internal void Serialize(Wallet wallet, byte[] iDToken)
    {
      SerializeUnsigned();

      byte[] signature = wallet.GetSignature(Crypto.ComputeHash160(KeyPublic), [.. iDToken, .. TXRaw]);

      TXRaw = [.. TXRaw, (byte)signature.Length, .. signature];
    }

    internal void SerializeUnsigned()
    {
      List<byte> tXRaw =
      [
        .. KeyPublic,
        .. BitConverter.GetBytes(HeightAccountCreated),
        .. BitConverter.GetBytes(Nonce),
        .. BitConverter.GetBytes(Fee),
      ];

      SerializeTXOutputs(tXRaw);

      tXRaw.AddRange(BitConverter.GetBytes(LockTime));

      TXRaw = tXRaw.ToArray();

      Hash = Crypto.ComputeHash256(TXRaw);
    }
  }
}