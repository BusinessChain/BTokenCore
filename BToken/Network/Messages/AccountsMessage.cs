namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class AccountsMessage : NetworkMessage
  {
    internal const string Command = "accounts";

    const int COUNT_MAX_IDS_ACCOUNT = 2 * BlockchainBToken.COUNT_SEGMENTS;
    const int SIZE_BUFFER_PAYLOAD = 9 + COUNT_MAX_IDS_ACCOUNT * Crypto.LENGTH_HASH160;
    const int MAX_LEVEL_DOS = 30;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 30;


    internal AccountsMessage()
      : base(SIZE_BUFFER_PAYLOAD, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static bool IsTXMatching(TX tX, HashSet<byte[]> iDsAccount)
    {
      return iDsAccount.Contains(((BlockchainBToken.TXBToken)tX).IDAccountSource)
        || tX.TXOutputs.OfType<TXOutputP2PKH>().Any(o => iDsAccount.Contains(o.IDAccount));
    }

    internal override async Task Run(Peer peer)
    {
      int index = 0;

      int countIDsAccount = VarInt.GetInt(Payload, ref index);

      if (countIDsAccount > COUNT_MAX_IDS_ACCOUNT)
        throw new ProtocolException($"Count {countIDsAccount} of account IDs exceeds limit {COUNT_MAX_IDS_ACCOUNT}.");

      if (index + countIDsAccount * Crypto.LENGTH_HASH160 != LengthDataPayload)
        throw new ProtocolException($"Length {LengthDataPayload} of accounts payload does not match {countIDsAccount} account IDs.");

      HashSet<byte[]> iDsAccount = new(new EqualityComparerByteArray());

      for (int i = 0; i < countIDsAccount; i++)
        iDsAccount.Add(Payload.ReadBytes(ref index, Crypto.LENGTH_HASH160));

      ((PeerBToken)peer).IDsAccountReceived = iDsAccount;
    }
  }
}
