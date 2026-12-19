namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class CustomTokensPrecedence
  {
    HashSet<byte[]> KeysDeleted = new(new EqualityComparerByteArray());

    HashSet<byte[]> KeysRevoked = new(new EqualityComparerByteArray());


    internal CustomTokensPrecedence(List<TX> tXs)
    {
      foreach (TXBToken tX in tXs)
        foreach (TXOutput tXOutput in tX.TXOutputs)
          if (tXOutput is TXOutputCustomTokenDeletion tXOutputDeletion)
            KeysDeleted.Add([.. tXOutputDeletion.IDAccountOrAtomicSwap, .. tX.IDAccountSource]);
          else if (tXOutput is TXOutputCustomTokenAcceptance { IsRevocation: true } tXOutputRevocation)
            KeysRevoked.Add([.. tX.IDAccountSource, .. tXOutputRevocation.IDCustomToken]);
    }

    internal bool IsTransferYielding(TXBToken tX)
    {
      return tX.GetCustomTokenMoved() is (byte[] iDCustomToken, _) && KeysDeleted.Contains([.. tX.IDAccountSource, .. iDCustomToken])
        || tX.GetOutputCustomToken() is TXOutputCustomToken tXOutput && KeysRevoked.Contains([.. tXOutput.IDAccount, .. tXOutput.IDCustomToken]);
    }
  }
}
