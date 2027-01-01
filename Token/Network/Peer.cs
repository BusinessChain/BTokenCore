using System.Buffers;

namespace BTokenCore;

internal partial class Network
{
  protected abstract class Peer
  {
    const int TIMESPAN_HEARTBEAT_MILLISECONDS = 1000;
    static readonly int[] SECONDS_DELAY_RETRY_REFUSED = [10, 30, 60, 180];

    static int CountPeersCreated;
    internal string ID = Interlocked.Increment(ref CountPeersCreated).ToString();

    internal Dictionary<string, NetworkMessage> MessagesByCommand;

    internal Network Network;

    internal ISocketCommunication SocketCommunication;

    internal enum ConnectionType { OUTBOUND, INBOUND };
    internal ConnectionType Connection;

    internal enum StateProtocol
    {
      Handshake,
      Idle,
      HeaderDownload,
      BlockDownload,
      AccountsDownload,
      BlocksCompactDownload
    }

    internal StateProtocol StateCurrent = StateProtocol.Handshake;

    internal bool IsDisposed;
    internal CancellationTokenSource CancellationDisposed = new();

    internal DateTime TimeConnected;

    internal DateTime TimeRequestHeaders;

    internal SemaphoreSlim SemaphorePeer = new(1);

    internal HashSet<byte[]> HashesRefused = new(new EqualityComparerByteArray());

    internal Dictionary<byte[], (int countRefusals, DateTime timeRefusedLast)> HashesBlockRefused = new(new EqualityComparerByteArray());

    internal TaskCompletionSource HandshakeCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);


    protected Peer(
      Network network,
      ISocketCommunication socketCommunication,
      ConnectionType connection)
    {
      Network = network;

      MessagesByCommand = new()
      {
        { PingMessage.Command, new PingMessage() },
        { PongMessage.Command, new PongMessage() },
        { AddressMessage.Command, new AddressMessage() },
        { GetAddrMessage.Command, new GetAddrMessage() },
        { UnknownMessage.Command, new UnknownMessage() }
      };

      SocketCommunication = socketCommunication;
      Connection = connection;
    }

    internal virtual bool CanDeliverBlock(Header header)
    {
      if (!HashesBlockRefused.TryGetValue(header.Hash, out (int countRefusals, DateTime timeRefusedLast) refusal))
        return true;

      int secondsDelay = SECONDS_DELAY_RETRY_REFUSED[Math.Min(refusal.countRefusals, SECONDS_DELAY_RETRY_REFUSED.Length) - 1];

      return DateTime.UtcNow - refusal.timeRefusedLast >= TimeSpan.FromSeconds(secondsDelay);
    }

    protected virtual async Task RelayTXs()
    { }

    protected virtual bool IsMessageAllowed(NetworkMessage message)
    {
      return true;
    }

    internal async Task Start(int heightBlockchainTip)
    {
      await SocketCommunication.Start(Network.ConfigurationNetwork.MagicBytes);

      StartMessageReceiver();
      StartHeartbeat();

      if (Connection == ConnectionType.OUTBOUND)
        await VersionMessage.SendVersion(this, heightBlockchainTip);

      await HandshakeCompleted.Task.WaitAsync(TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS));

      TimeConnected = DateTime.UtcNow;
    }

    internal void CompleteHandshake()
    {
      StateCurrent = StateProtocol.Idle;
      HandshakeCompleted.TrySetResult();
    }

    internal string GetIP()
    {
      return SocketCommunication.GetIP();
    }

    internal void Dispose()
    {
      SocketCommunication.Dispose();
      CancellationDisposed.Cancel();
    }

    async Task StartMessageReceiver()
    {
      try
      {
        while (true)
        {
          string commandMessage = await SocketCommunication.ReceiveCommandMessageNext();

          await SemaphorePeer.WaitAsync().ConfigureAwait(false);

          try
          {
            NetworkMessage message = MessagesByCommand.GetValueOrDefault(
              commandMessage,
              MessagesByCommand[UnknownMessage.Command]);

            if (!IsMessageAllowed(message))
              throw new ProtocolException($"Received {commandMessage} message before the admission.");

            int lengthPayload = await SocketCommunication.ReceiveLengthPayloadNext();
            int lengthPayloadMax = message.GetLengthPayloadMax(this);

            if (lengthPayload < 0 || lengthPayload > lengthPayloadMax)
              throw new ProtocolException($"Payload length {lengthPayload} of {commandMessage} message exceeds limit {lengthPayloadMax}.");

            message.Payload = ArrayPool<byte>.Shared.Rent(lengthPayload);

            try
            {
              await SocketCommunication.ReceivePayloadNext(message.Payload, lengthPayload);
              message.LengthDataPayload = lengthPayload;

              message.IncrementDOSMonitor();

              await message.Run(this);
            }
            finally
            {
              ArrayPool<byte>.Shared.Return(message.Payload);
              message.Payload = null;
            }
          }
          finally
          {
            SemaphorePeer.Release();
          }
        }
      }
      finally
      {
        IsDisposed = true;
        Dispose();
        HandshakeCompleted.TrySetCanceled();

        Network.RemovePeer(this);
      }
    }

    async Task StartHeartbeat()
    {
      while (true)
      {
        await Task.Delay(TIMESPAN_HEARTBEAT_MILLISECONDS).ConfigureAwait(false);

        if (IsDisposed)
          return;

        try
        {
          if (StateCurrent != StateProtocol.Handshake)
          {
            await ((PingMessage)MessagesByCommand[PingMessage.Command]).Ping(this);

            await RelayTXs();
          }

          if (!SemaphorePeer.Wait(0))
            continue;

          try
          {
            BlockMessage blockMessage = (BlockMessage)MessagesByCommand[BlockMessage.Command];

            if (blockMessage.BlockDownload.Header == null && StateCurrent != StateProtocol.AccountsDownload && StateCurrent != StateProtocol.BlocksCompactDownload)
            {
              if (StateCurrent == StateProtocol.Idle)
                await blockMessage.RequestBlockNext(this);
              else if (StateCurrent == StateProtocol.HeaderDownload
                && DateTime.UtcNow - TimeRequestHeaders > TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS))
                Dispose();
            }
            else if (DateTime.UtcNow - blockMessage.TimeRequest > TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS))
              Dispose();
          }
          finally
          {
            SemaphorePeer.Release();
          }
        }
        catch
        {
          Dispose();
        }
      }
    }
  }
}
