namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected class CustomTokensBlockNext
  {
    DatabaseAccounts Accounts;

    Dictionary<byte[], CustomTokens> CustomTokensByIDAccount = new(new EqualityComparerByteArray());

    HashSet<byte[]> IDsAccountSourceFailed = new(new EqualityComparerByteArray());


    internal CustomTokensBlockNext(DatabaseAccounts accounts)
    {
      Accounts = accounts;
    }

    internal bool TryApplyTX(TXBToken tX)
    {
      if (IDsAccountSourceFailed.Contains(tX.IDAccountSource))
        return false;

      if (!CustomTokens.IsConcerned(tX))
        return true;

      CustomTokens customTokensSource = LoadCustomTokens(tX.IDAccountSource);
      TXOutputCustomToken tXOutput = tX.GetOutputCustomToken();
      CustomTokens customTokensReceiving = tXOutput == null ? null : LoadCustomTokens(tXOutput.IDAccount);

      try
      {
        customTokensSource.VerifyTX(tX);
        customTokensReceiving?.VerifyReceive(tXOutput);
      }
      catch (ProtocolException)
      {
        IDsAccountSourceFailed.Add(tX.IDAccountSource);
        return false;
      }

      customTokensSource.ApplyTX(tX);
      customTokensReceiving?.Receive(tXOutput);

      return true;
    }

    CustomTokens LoadCustomTokens(byte[] iDAccount)
    {
      if (!CustomTokensByIDAccount.TryGetValue(iDAccount, out CustomTokens customTokens))
      {
        customTokens = Accounts.LoadAccountNext(iDAccount)?.CustomTokens ?? new CustomTokens();
        CustomTokensByIDAccount.Add(iDAccount, customTokens);
      }

      return customTokens;
    }
  }
}
