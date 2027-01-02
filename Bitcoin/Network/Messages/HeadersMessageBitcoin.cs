namespace BTokenCore;

internal partial class NetworkBitcoin : Network
{
  class HeadersMessageBitcoin : HeadersMessage
  {
    const string COMMAND_GET_HEADERS = "getheaders";


    internal override async Task Run(Peer peer)
    {
      int startIndex = 0;
      int countHeaders = VarInt.GetInt(Payload, ref startIndex);

      if (countHeaders > COUNT_MAX_HEADERS)
        throw new ProtocolException($"Too many headers {countHeaders} in headers message.");

      if (countHeaders == 0)
      {
        if (peer.StateCurrent == Peer.StateProtocol.HeaderDownload)
          await CompleteHeaderDownload(peer);

        return;
      }

      List<Header> headers = new();

      for (int i = 0; i < countHeaders; i++)
      {
        headers.Add(peer.Network.Blockchain.Parser.ParseHeader(Payload, ref startIndex));
        VarInt.GetInt(Payload, ref startIndex);
      }

      Header headerTipReceivedLast = await peer.Network.Blockchain.RunLocked(() => peer.Network.Blockchain.InsertHeadersInTree(headers));

      if (headerTipReceivedLast != null)
        ((PeerBitcoin)peer).HeaderTipReceivedLast = headerTipReceivedLast;

      if (peer.StateCurrent == Peer.StateProtocol.HeaderDownload)
      {
        if (headerTipReceivedLast != null)
        {
          DOSMonitor.Decrement(1);
          await SendGetHeaders(peer, [headerTipReceivedLast.Hash]);
        }
        else
          await CompleteHeaderDownload(peer);
      }
    }

    internal static async Task SendGetHeaders(Peer peer, List<byte[]> locator)
    {
      List<byte> payload = new();

      payload.AddRange(BitConverter.GetBytes(peer.Network.ConfigurationNetwork.ProtocolVersion));
      payload.AddRange(VarInt.GetBytes(locator.Count()));

      foreach (byte[] locatorHash in locator)
        payload.AddRange(locatorHash);

      payload.AddRange("0000000000000000000000000000000000000000000000000000000000000000".ToBinary());

      byte[] buffer = payload.ToArray();

      peer.StateCurrent = Peer.StateProtocol.HeaderDownload;
      peer.TimeRequestHeaders = DateTime.UtcNow;

      await peer.SocketCommunication.SendMessage(COMMAND_GET_HEADERS, buffer.Length, buffer);
    }

    static async Task CompleteHeaderDownload(Peer peer)
    {
      peer.StateCurrent = Peer.StateProtocol.Idle;

      NetworkBitcoin network = (NetworkBitcoin)peer.Network;

      if (network.Settler == null)
        return;

      try
      {
        await network.Blockchain.RunLocked(network.Settler.ReplacePayments);
      }
      catch (Exception exception)
      {
        Console.WriteLine($"Check of the waiting payments failed: {exception}");
      }
    }
  }
}
