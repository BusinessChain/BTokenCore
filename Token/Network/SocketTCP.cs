using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;


namespace BTokenCore;

public partial class CommunicationTCP : ICommunication
{
  internal class SocketTCP : ISocketCommunication
  {
    TcpClient TcpClient;
    Stream NetworkStream;
    string IP;
    int Port;

    internal const int SIZE_COMMAND = 12;
    internal const int SIZE_CHECKSUM = 4;
    const int TIMEOUT_SEND_SECONDS = 1200;
    const int TIMEOUT_CONNECT_SECONDS = 5;

    byte[] MagicBytes;
    byte[] MagicBytesRead = new byte[4];
    byte[] CommandRead = new byte[SIZE_COMMAND];
    byte[] LengthRead = new byte[4];
    byte[] ChecksumRead = new byte[SIZE_CHECKSUM];

    SemaphoreSlim SemaphoreSendMessage = new(1);

    CancellationTokenSource Cancellation = new();


    internal SocketTCP(string iPAddress, int port)
    {
      TcpClient = new TcpClient();
      IP = iPAddress;
      Port = port;
    }

    internal SocketTCP(TcpClient tcpClient)
    {
      TcpClient = tcpClient;

      IPEndPoint iPEndPoint = TcpClient.Client.RemoteEndPoint as IPEndPoint;

      IP = iPEndPoint.Address.ToString();
      Port = iPEndPoint.Port;
    }

    public async Task Start(byte[] magicBytes)
    {
      MagicBytes = magicBytes;

      if (!TcpClient.Connected)
      {
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(TIMEOUT_CONNECT_SECONDS));

        await TcpClient.ConnectAsync(IP, Port, cancellation.Token).ConfigureAwait(false);
      }

      NetworkStream = TcpClient.GetStream();
    }

    public async Task SendMessage(string commandString, int lengthDataPayload, byte[] payload, ReadOnlyMemory<byte> payloadAppended = default)
    {
      await SemaphoreSendMessage.WaitAsync().ConfigureAwait(false);

      try
      {
        using IncrementalHash hashPayload = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        hashPayload.AppendData(payload, 0, lengthDataPayload);
        hashPayload.AppendData(payloadAppended.Span);

        byte[] checksum = SHA256.HashData(hashPayload.GetHashAndReset());

        byte[] header = [
          .. MagicBytes,
          .. Encoding.ASCII.GetBytes(commandString.PadRight(SIZE_COMMAND, '\0')),
          .. BitConverter.GetBytes(lengthDataPayload + payloadAppended.Length),
          .. checksum[..SIZE_CHECKSUM]];

        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(TIMEOUT_SEND_SECONDS));

        await NetworkStream.WriteAsync(header, cancellation.Token).ConfigureAwait(false);
        await NetworkStream.WriteAsync(payload.AsMemory(0, lengthDataPayload), cancellation.Token).ConfigureAwait(false);
        await NetworkStream.WriteAsync(payloadAppended, cancellation.Token).ConfigureAwait(false);
      }
      catch
      {
        TcpClient.Dispose();
        throw;
      }
      finally
      {
        SemaphoreSendMessage.Release();
      }
    }

    public async Task<string> ReceiveCommandMessageNext()
    {
      await ReadBytes(MagicBytesRead, 4);

      if (!MagicBytesRead.IsAllBytesEqual(MagicBytes))
        throw new ProtocolException($"Magic bytes {MagicBytesRead.ToHexString()} do not match {MagicBytes.ToHexString()}.");

      await ReadBytes(CommandRead, CommandRead.Length);

      return Encoding.ASCII.GetString(CommandRead).TrimEnd('\0');
    }

    public async Task<int> ReceivePayloadNext(byte[] buffer, int lengthPayloadMax)
    {
      await ReadBytes(LengthRead, LengthRead.Length);
      int lengthDataPayload = BitConverter.ToInt32(LengthRead);

      await ReadBytes(ChecksumRead, 4);

      int lengthLimit = Math.Min(buffer.Length, lengthPayloadMax);

      if (lengthDataPayload < 0 || lengthDataPayload > lengthLimit)
        throw new ProtocolException(
          $"Payload length {lengthDataPayload} exceeds limit {lengthLimit}.");

      await ReadBytes(buffer, lengthDataPayload);

      return lengthDataPayload;
    }

    public void Dispose()
    {
      TcpClient.Dispose();
    }

    public string GetIP()
    {
      return IP;
    }


    async Task ReadBytes(byte[] buffer, int bytesToRead)
    {
      int offset = 0;

      while (bytesToRead > 0)
      {
        int chunkSize = await NetworkStream.ReadAsync(
          buffer,
          offset,
          bytesToRead,
          Cancellation.Token).ConfigureAwait(false);

        if (chunkSize == 0)
          throw new IOException("Stream returns 0 bytes signifying end of stream.");

        offset += chunkSize;
        bytesToRead -= chunkSize;
      }
    }
  }
}
