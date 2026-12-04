namespace BTokenCore;

internal interface ISocketCommunication
{
  internal Task Start(byte[] magicBytes);
  internal Task SendMessage(string commandString, int lengthDataPayload, byte[] payload);
  internal Task<string> ReceiveCommandMessageNext();
  internal Task<int> ReceivePayloadNext(byte[] buffer, int lengthPayloadMax);
  internal void Dispose();
  internal string GetIP();
}

public interface ICommunication
{
  internal void StartListenerCommunicationInbound(int port);

  internal Task<ISocketCommunication> AcceptSocketCommunicationInbound();

  internal ISocketCommunication GetSocketCommunication(int port, string address);
}