namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class CustomTokensPrecedence
  {
    HashSet<byte[]> KeysDeleted = new(new EqualityComparerByteArray());

    HashSet<byte[]> KeysRevoked = new(new EqualityComparerByteArray());

    Dictionary<string, TXBToken> TXsRegisteringByName = new();


    internal CustomTokensPrecedence(List<TX> tXs)
    {
      foreach (TXBToken tX in tXs)
      {
        if (CustomTokens.GetNameRegistered(tX) is string name)
          TXsRegisteringByName.TryAdd(name, tX);

        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputCustomTokenDeletion tXOutputDeletion)
            KeysDeleted.Add([.. tXOutputDeletion.IDAccountOrAtomicSwap, .. tX.IDAccountSource]);
          else if (tXOutput is TXOutputCustomTokenAcceptance { IsRevocation: true } tXOutputRevocation)
            KeysRevoked.Add([.. tX.IDAccountSource, .. tXOutputRevocation.IDCustomToken]);
      }
    }

    internal bool IsNameYielding(TXBToken tX)
    {
      return CustomTokens.GetNameRegistered(tX) is string name && TXsRegisteringByName[name] != tX;
    }

    internal bool IsTransferYielding(TXBToken tX)
    {
      return tX.GetCustomTokenMoved() is (byte[] iDCustomToken, _) && KeysDeleted.Contains([.. tX.IDAccountSource, .. iDCustomToken])
        || tX.GetOutputCustomToken() is TXOutputCustomToken tXOutput && KeysRevoked.Contains([.. tXOutput.IDAccount, .. tXOutput.IDCustomToken]);
    }
  }
}
