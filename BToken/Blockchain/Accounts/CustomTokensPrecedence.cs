namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class CustomTokensPrecedence
  {
    HashSet<byte[]> KeysDeleted = new(new EqualityComparerByteArray());

    HashSet<byte[]> KeysRevoked = new(new EqualityComparerByteArray());

    HashSet<byte[]> KeysCreationYielding = new(new EqualityComparerByteArray());

    Dictionary<string, byte[]> IDsAccountCreatingByName = new();


    internal CustomTokensPrecedence(List<TX> tXs)
    {
      foreach (TXBToken tX in tXs)
        if (tX.GetIssuanceCreated() is Issuance issuance && !IDsAccountCreatingByName.TryAdd(issuance.GetName(), tX.IDAccountSource) && IsCreationYielding(tX))
          KeysCreationYielding.Add([.. tX.IDAccountSource, .. issuance.IDCustomToken]);

      foreach (TXBToken tX in tXs)
      {
        foreach (TXOutputCustomTokenDeletion tXOutput in EnumerateDeletionsEffective(tX))
          KeysDeleted.Add([.. tXOutput.IDAccountOrAtomicSwap, .. tXOutput.IDCustomToken]);

        foreach (TXOutputCustomTokenAcceptance tXOutput in EnumerateAcceptancesEffective(tX).Where(o => o.IsRevocation))
          KeysRevoked.Add([.. tX.IDAccountSource, .. tXOutput.IDCustomToken]);
      }
    }

    internal bool IsCreationYielding(TXBToken tX)
    {
      return tX.GetIssuanceCreated() is Issuance issuance
        && IDsAccountCreatingByName.TryGetValue(issuance.GetName(), out byte[] iDAccount)
        && !iDAccount.IsAllBytesEqual(tX.IDAccountSource);
    }

    bool IsIssuanceYielding(TXBToken tX, byte[] iDCustomToken)
    {
      return KeysCreationYielding.Contains([.. tX.IDAccountSource, .. iDCustomToken]);
    }

    internal IEnumerable<TXOutputCustomTokenDeletion> EnumerateDeletionsEffective(TXBToken tX)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenDeletion>().Where(o => !IsIssuanceYielding(tX, o.IDCustomToken));
    }

    internal IEnumerable<TXOutputCustomTokenAcceptance> EnumerateAcceptancesEffective(TXBToken tX)
    {
      return tX.TXOutputs.OfType<TXOutputCustomTokenAcceptance>().Where(o => !o.IsRevocation || !IsIssuanceYielding(tX, o.IDCustomToken));
    }

    internal bool IsTransferYielding(TXBToken tX)
    {
      return tX.GetCustomTokenMoved() is (byte[] iDCustomToken, _) && (KeysDeleted.Contains([.. tX.IDAccountSource, .. iDCustomToken]) || IsIssuanceYielding(tX, iDCustomToken))
        || tX.GetOutputCustomToken() is TXOutputCustomToken tXOutput && KeysRevoked.Contains([.. tXOutput.IDAccount, .. tXOutput.IDCustomToken]);
    }
  }
}
