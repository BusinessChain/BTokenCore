namespace BTokenCore;

internal partial class BlockchainBitcoin
{
  internal partial class SettlerBitcoin
  {
    internal List<Dictionary<string, object>> GetSnapshotPaymentsWithoutKey()
    {
      return LoadPaymentsWaiting(Blockchain.GetHeight())
        .Select(p => (p.iDAtomicSwap, iDsAccountInput: p.payment.GetIDsAccountInput()))
        .Where(p => !p.iDsAccountInput.All(WalletPayments.IsKeyOwned))
        .Select(p => new Dictionary<string, object>
        {
          ["iDAtomicSwap"] = p.iDAtomicSwap.ToHexString(),
          ["addresses"] = p.iDsAccountInput.Select(id => id.BinaryToBase58Check()).Distinct().ToList()
        })
        .ToList();
    }
  }
}
