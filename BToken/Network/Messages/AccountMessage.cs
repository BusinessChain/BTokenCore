namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class AccountMessage : NetworkMessage
  {
    internal const string Command = "account";

    const int LENGTH_ANSWER = 2 * sizeof(int) + sizeof(double);
    const int MAX_LEVEL_DOS = 1;
    const int AMOUNT_DRAIN_DOS_PER_10_MINUTES = 1;


    internal AccountMessage()
      : base(Crypto.LENGTH_HASH160, MAX_LEVEL_DOS, AMOUNT_DRAIN_DOS_PER_10_MINUTES)
    { }

    internal static async Task SendRequest(Peer peer, byte[] iDAccount)
    {
      await peer.SocketCommunication.SendMessage(Command, iDAccount.Length, iDAccount);
    }

    internal override async Task Run(Peer peer)
    {
      PeerBToken peerBToken = (PeerBToken)peer;
      BlockchainBToken blockchainBToken = peerBToken.BlockchainBToken;
      int lengthExpected = peer.Connection == Peer.ConnectionType.INBOUND ? Crypto.LENGTH_HASH160 : LENGTH_ANSWER;

      if (LengthDataPayload != lengthExpected)
        throw new ProtocolException($"Length {LengthDataPayload} of {Command} payload not equal to {lengthExpected}.");

      int index = 0;

      if (peer.Connection == Peer.ConnectionType.INBOUND)
      {
        byte[] iDAccount = Payload.ReadBytes(ref index, Crypto.LENGTH_HASH160);

        (BlockchainBToken.Account account, double feePerByte) = await blockchainBToken.RunLocked(() =>
          (blockchainBToken.IsSynced() ? blockchainBToken.GetAccount(iDAccount) : null, blockchainBToken.GetFeePerByteBlockNext()));

        byte[] answer = [
          .. BitConverter.GetBytes(account?.Nonce ?? 0),
          .. BitConverter.GetBytes(account?.HeightAccountCreated ?? 0),
          .. BitConverter.GetBytes(feePerByte)];

        await peer.SocketCommunication.SendMessage(Command, answer.Length, answer);
        return;
      }

      if (peerBToken.OfferAsked == null)
        throw new ProtocolException($"Received unrequested {Command} message.");

      peerBToken.OfferAsked.Nonce = Payload.Read<int>(ref index);
      peerBToken.OfferAsked.HeightAccountCreated = Payload.Read<int>(ref index);
      peerBToken.OfferAsked.FeePerByte = Payload.Read<double>(ref index);

      await blockchainBToken.RunLocked(() => ((NetworkBToken)peer.Network).Outbound.AddOffer(peerBToken.OfferAsked));
    }
  }
}
