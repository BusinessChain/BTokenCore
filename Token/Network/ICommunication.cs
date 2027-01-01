namespace BTokenCore;

internal interface ISocketCommunication
{
  internal Task Start(byte[] magicBytes);
  internal Task SendMessage(string commandString, int lengthDataPayload, byte[] payload, ReadOnlyMemory<byte> payloadAppended = default);
  internal Task<string> ReceiveCommandMessageNext();
  internal Task<int> ReceiveLengthPayloadNext();
  internal Task ReceivePayloadNext(byte[] buffer, int lengthPayload);
  internal void Dispose();
  internal string GetIP();
  internal string GetEndPoint();
}

public interface ICommunication
{
  internal void StartListenerCommunicationInbound(int port);

  internal Task<ISocketCommunication> AcceptSocketCommunicationInbound();

  internal ISocketCommunication GetSocketCommunication(int port, string address);
}