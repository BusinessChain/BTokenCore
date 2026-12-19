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
            KeysDeleted.Add([.. tXOutputDeletion.IDAccount, .. tX.IDAccountSource]);
          else if (tXOutput is TXOutputCustomTokenAcceptance { IsRevocation: true } tXOutputRevocation)
            KeysRevoked.Add([.. tX.IDAccountSource, .. tXOutputRevocation.IDCustomToken]);
    }

    internal bool IsTransferYielding(TXBToken tX)
    {
      return tX.GetOutputCustomToken() is TXOutputCustomToken tXOutput
        && (KeysDeleted.Contains([.. tX.IDAccountSource, .. tXOutput.IDCustomToken])
          || KeysRevoked.Contains([.. tXOutput.IDAccount, .. tXOutput.IDCustomToken]));
    }
  }
}
