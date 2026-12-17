using System.Net;
using System.Text.Json;

namespace BTokenCore;

public partial class Node
{
  internal class RPCServer
  {
    Node Node;
    HttpListener HttpListener = new();
    RecordTransitions Transitions;


    public RPCServer(Node node, int port)
    {
      Node = node;
      Transitions = new([node.NetworkBitcoin.Blockchain, node.NetworkBToken.Blockchain]);
      HttpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public async Task Start()
    {
      HttpListener.Start();

      while (true)
      {
        HttpListenerContext context = await HttpListener.GetContextAsync().ConfigureAwait(false);

        if (context.Request.HttpMethod == "POST")
          Serve(context);
        else
        {
          context.Response.StatusCode = 405;
          context.Response.Close();
        }
      }
    }

    async Task Serve(HttpListenerContext context)
    {
      try
      {
        using MemoryStream request = new();
        await context.Request.InputStream.CopyToAsync(request).ConfigureAwait(false);

        byte[] response = await Respond(request.ToArray()).ConfigureAwait(false);

        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = response.Length;
        await context.Response.OutputStream.WriteAsync(response).ConfigureAwait(false);
        context.Response.Close();
      }
      catch (HttpListenerException)
      { }
    }

    async Task<byte[]> Respond(byte[] message)
    {
      Dictionary<string, object> response = new() { ["jsonrpc"] = "2.0", ["id"] = null };

      try
      {
        using JsonDocument request = JsonDocument.Parse(message);

        JsonElement root = request.RootElement;

        if (root.TryGetProperty("id", out JsonElement id))
          response["id"] = id.Clone();

        root.TryGetProperty("params", out JsonElement parameters);

        string method = root.GetProperty("method").GetString();

        object result = null;

        switch (method)
        {
          case "startMining":
            await StartMining(
              ReadInt64(parameters, "budget"),
              ReadString(parameters, "keyPublicExtended")).ConfigureAwait(false);
            break;

          case "stopMining":
            await StopMining().ConfigureAwait(false);
            break;

          case "createTXBTokenUnsigned":
            result = await CreateTXBTokenUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadArray(parameters, "outputs")
                .Select((o, i) => (TXOutput)new TXOutputP2PKH(ReadInt64(o, "value", $"outputs[{i}]."), ReadIDAccount(o, "address", $"outputs[{i}].")))
                .ToList()).ConfigureAwait(false);
            break;

          case "createTXAtomicSwapUnsigned":
            result = await CreateTXAtomicSwapUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadInt64(parameters, "value"),
              ReadInt64(parameters, "amountBitcoin"),
              ReadInt32(parameters, "countBlocksReservationExpires")).ConfigureAwait(false);
            break;

          case "submitTXBTokenSigned":
            await SubmitTXBTokenSigned(
              ReadBytesHex(parameters, "tXUnsigned"),
              ReadBytesHex(parameters, "signature")).ConfigureAwait(false);
            break;

          case "getKeysMiner":
            result = await GetKeysMiner().ConfigureAwait(false);
            break;

          case "withdrawBitcoin":
            result = await WithdrawBitcoin(
              ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "fee")).ConfigureAwait(false);
            break;

          case "reserveAtomicSwap":
            result = await SendTXSettlement(
              ReadIDAtomicSwap(parameters),
              ReadIDAccount(parameters, "addressReceive"),
              null,
              0,
              ReadInt64(parameters, "fee")).ConfigureAwait(false);
            break;

          case "payAtomicSwap":
            result = await SendTXSettlement(
              ReadIDAtomicSwap(parameters),
              ReadIDAccount(parameters, "addressReceive"),
              ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "amountBitcoin"),
              ReadInt64(parameters, "fee")).ConfigureAwait(false);
            break;

          case "importKeysMiner":
            await ImportKeysMiner(ReadStrings(parameters, "bitcoin")).ConfigureAwait(false);
            break;

          case "getAccount":
            result = await GetAccount(ReadIDAccount(parameters, "address")).ConfigureAwait(false);
            break;

          case "getTXsAccount":
            result = await GetTXsAccount(
              ReadIDAccount(parameters, "address"),
              ReadInt32(parameters, "height")).ConfigureAwait(false);
            break;

          case "getAtomicSwaps":
            result = await GetAtomicSwaps().ConfigureAwait(false);
            break;

          case "getBalanceAccount":
            result = await GetBalanceAccount(ReadIDAccount(parameters, "address")).ConfigureAwait(false);
            break;

          case "setInbound":
            Node.NetworkBToken.SetInboundNextStart(
              ReadBool(parameters, "isEnabled"),
              ReadInt32(parameters, "countBoxes"));
            break;

          case "getSnapshotState":
            result = await GetSnapshotState(
              ReadInt32(parameters, "secondsAgeMax"),
              ReadInt32(parameters, "countTXsPool")).ConfigureAwait(false);
            break;

          case "getTXsBlock":
            result = await GetTXsBlock(
              ReadString(parameters, "blockchain"),
              ReadString(parameters, "hash")).ConfigureAwait(false);
            break;

          default:
            throw new ProtocolException($"Method {method} not found.");
        }

        response["result"] = result;
      }
      catch (Exception exception)
      {
        Dictionary<string, object> error = new() { ["code"] = -32000, ["message"] = exception.Message };

        if (exception is ProtocolException exceptionProtocol && exceptionProtocol.Parameters.Count > 0)
          error["data"] = new Dictionary<string, object> { ["parameters"] = exceptionProtocol.Parameters };

        response["error"] = error;
      }

      return JsonSerializer.SerializeToUtf8Bytes(response);
    }

    static JsonElement GetParameter(JsonElement element, string property, string name)
    {
      if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out JsonElement parameter))
        throw new ProtocolException($"The parameter {name} is missing.", name);

      if (parameter.ValueKind == JsonValueKind.Null)
        throw new ProtocolException($"The parameter {name} is empty.", name);

      return parameter;
    }

    static long ReadInt64(JsonElement element, string property, string prefix = "")
    {
      string name = prefix + property;
      JsonElement parameter = GetParameter(element, property, name);

      if (parameter.ValueKind != JsonValueKind.Number || !parameter.TryGetInt64(out long value))
        throw new ProtocolException($"The parameter {name} must be an integer.", name);

      return value;
    }

    static int ReadInt32(JsonElement element, string property)
    {
      long value = ReadInt64(element, property);

      if (value < int.MinValue || value > int.MaxValue)
        throw new ProtocolException($"The parameter {property} is out of range.", property);

      return (int)value;
    }

    static bool ReadBool(JsonElement element, string property)
    {
      JsonElement parameter = GetParameter(element, property, property);

      if (parameter.ValueKind != JsonValueKind.True && parameter.ValueKind != JsonValueKind.False)
        throw new ProtocolException($"The parameter {property} must be true or false.", property);

      return parameter.GetBoolean();
    }

    static string ReadString(JsonElement element, string property, string prefix = "")
    {
      string name = prefix + property;
      JsonElement parameter = GetParameter(element, property, name);

      if (parameter.ValueKind != JsonValueKind.String)
        throw new ProtocolException($"The parameter {name} must be a text.", name);

      string value = parameter.GetString();

      if (value.Length == 0)
        throw new ProtocolException($"The parameter {name} is empty.", name);

      return value;
    }

    static List<JsonElement> ReadArray(JsonElement element, string property)
    {
      JsonElement parameter = GetParameter(element, property, property);

      if (parameter.ValueKind != JsonValueKind.Array)
        throw new ProtocolException($"The parameter {property} must be a list.", property);

      return parameter.EnumerateArray().ToList();
    }

    static List<string> ReadStrings(JsonElement element, string property)
    {
      List<JsonElement> entries = ReadArray(element, property);

      if (entries.Any(k => k.ValueKind != JsonValueKind.String || k.GetString().Length == 0))
        throw new ProtocolException($"The parameter {property} contains an entry that is empty or not a text.", property);

      return entries.Select(k => k.GetString()).ToList();
    }

    static byte[] ReadBytesHex(JsonElement element, string property)
    {
      string hex = ReadString(element, property);

      try
      {
        return Convert.FromHexString(hex);
      }
      catch (FormatException)
      {
        throw new ProtocolException($"The parameter {property} is not hexadecimal.", property);
      }
    }

    static byte[] ReadIDAtomicSwap(JsonElement element)
    {
      byte[] iDAtomicSwap = ReadBytesHex(element, "iDAtomicSwap");

      if (iDAtomicSwap.Length != Crypto.LENGTH_HASH160)
        throw new ProtocolException($"The parameter iDAtomicSwap must have {Crypto.LENGTH_HASH160} bytes.", "iDAtomicSwap");

      return iDAtomicSwap;
    }

    static byte[] ReadIDAccount(JsonElement element, string property, string prefix = "")
    {
      string address = ReadString(element, property, prefix);

      try
      {
        return address.Base58CheckToBinary();
      }
      catch (FormatException exception)
      {
        throw new ProtocolException(exception.Message, prefix + property);
      }
    }

    async Task StartMining(long budget, string keyPublicExtended)
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.MinerBToken.StartMining(budget, keyPublicExtended));
    }

    async Task StopMining()
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.MinerBToken.StopMining(null));
    }

    async Task<Dictionary<string, object>> GetSnapshotState(int secondsAgeMax, int countTXsPool)
    {
      return new Dictionary<string, object>
      {
        ["networks"] = new Dictionary<string, object>
        {
          ["Bitcoin"] = Node.NetworkBitcoin.GetSnapshotState(),
          ["BToken"] = Node.NetworkBToken.GetSnapshotState()
        },
        ["settingsInboundBToken"] = Node.NetworkBToken.GetSnapshotSettingsInbound(),
        ["inboundBToken"] = Node.NetworkBToken.GetSnapshotInbound(),
        ["blocksDelivered"] = new Dictionary<string, object>
        {
          ["Bitcoin"] = Node.NetworkBitcoin.GetSnapshotBlocksDelivered(),
          ["BToken"] = Node.NetworkBToken.GetSnapshotBlocksDelivered()
        },
        ["blocksRejectedNetworkBToken"] = Node.NetworkBToken.GetSnapshotBlocksRejected(),
        ["tXsSentBitcoin"] = Node.NetworkBitcoin.GetSnapshotTXsSent(),
        ["tXsSentBToken"] = Node.NetworkBToken.GetSnapshotTXsSent(),
        ["blocksServedBToken"] = Node.NetworkBToken.GetSnapshotBlocksServed(),
        ["blockchains"] = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
        {
          Dictionary<string, object> snapshotBitcoin = Node.NetworkBitcoin.Blockchain.GetSnapshotState(secondsAgeMax);
          snapshotBitcoin["anchorer"] = Node.MinerBToken.AnchorerParent.GetSnapshotState();

          Dictionary<string, object> snapshotBToken = Node.NetworkBToken.BlockchainBToken.GetSnapshotState(secondsAgeMax);
          snapshotBToken["miner"] = Node.MinerBToken.GetSnapshotState();
          snapshotBToken["tXPool"] = Node.NetworkBToken.BlockchainBToken.GetSnapshotTXPool(countTXsPool);

          return new Dictionary<string, object>
          {
            ["Bitcoin"] = snapshotBitcoin,
            ["BToken"] = snapshotBToken,
            ["reorg"] = Transitions.GetSnapshotState()
          };
        })
      };
    }

    async Task<List<Dictionary<string, object>>> GetTXsBlock(string nameBlockchain, string hash)
    {
      Blockchain blockchain = nameBlockchain switch
      {
        "Bitcoin" => Node.NetworkBitcoin.Blockchain,
        "BToken" => Node.NetworkBToken.BlockchainBToken,
        _ => throw new ProtocolException($"The blockchain {nameBlockchain} does not exist.", "blockchain")
      };

      byte[] hashBlock;

      try
      {
        hashBlock = hash.ToBinary();
      }
      catch (FormatException)
      {
        throw new ProtocolException("The parameter hash is not hexadecimal.", "hash");
      }

      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
        blockchain.GetBlockStoredParsed(hashBlock) is Block block
          ? block.TXs.Concat(block.TXsWallet).Select(t => t.GetSnapshotState()).ToList()
          : null);
    }

    async Task<Dictionary<string, object>> CreateTXAtomicSwapUnsigned(byte[] keyPublic, long fee, long value, long amountBitcoin, int countBlocksReservationExpires)
    {
      BlockchainBToken.TXOutputAtomicSwap tXOutputAtomicSwap = new()
      {
        Value = value,
        AmountBitcoin = amountBitcoin,
        CountBlocksReservationExpires = countBlocksReservationExpires
      };

      tXOutputAtomicSwap.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputAtomicSwap]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXBTokenUnsigned(byte[] keyPublic, long fee, List<TXOutput> tXOutputs)
    {
      BlockchainBToken.TXBToken tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.NetworkBToken.BlockchainBToken.CreateTXBTokenUnsigned(keyPublic, fee, tXOutputs));

      return new Dictionary<string, object>
      {
        ["tXUnsigned"] = Convert.ToHexString(tX.TXRaw),
        ["dataToBeSigned"] = Convert.ToHexString([.. Node.NetworkBToken.BlockchainBToken.IDToken, .. tX.TXRaw]),
        ["hash"] = Convert.ToHexString(tX.Hash),
        ["nonce"] = tX.Nonce,
        ["heightAccountCreated"] = tX.HeightAccountCreated
      };
    }

    async Task<Dictionary<string, object>> GetKeysMiner()
    {
      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() => new Dictionary<string, object>
      {
        ["bitcoin"] = Node.MinerBToken.AnchorerParent.Wallet.GetKeysPrivate()
      });
    }

    async Task<Dictionary<string, object>> WithdrawBitcoin(byte[] iDAccount, long fee)
    {
      BlockchainBitcoin.TXBitcoin tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        Node.MinerBToken.StopMining(BlockchainBToken.Miner.REASON_STOP_WITHDRAWAL);
        return ((BlockchainBitcoin.AnchorerBitcoin)Node.MinerBToken.AnchorerParent).CreateTXWithdrawal(iDAccount, fee);
      });

      return new Dictionary<string, object>
      {
        ["hash"] = tX.Hash.ToHexString(),
        ["value"] = tX.GetValueOutputs(),
        ["fee"] = tX.Fee
      };
    }

    async Task<Dictionary<string, object>> SendTXSettlement(byte[] iDAtomicSwap, byte[] iDAccountReceive, byte[] iDAccountPaid, long amountPaid, long fee)
    {
      BlockchainBitcoin.TXBitcoin tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
        ((BlockchainBitcoin.AnchorerBitcoin)Node.MinerBToken.AnchorerParent).CreateTXSettlement(iDAtomicSwap, iDAccountReceive, iDAccountPaid, amountPaid, fee));

      return new Dictionary<string, object>
      {
        ["hash"] = tX.Hash.ToHexString()
      };
    }

    async Task ImportKeysMiner(List<string> keysBitcoin)
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        try
        {
          Node.MinerBToken.AnchorerParent.Wallet.AddKeys(keysBitcoin);
        }
        catch (FormatException exception)
        {
          throw new ProtocolException(exception.Message, "bitcoin");
        }
      });
    }

    async Task<List<Dictionary<string, object>>> GetAtomicSwaps()
    {
      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (Node.NetworkBToken.BlockchainBToken.GetAtomicSwaps() is not { } atomicSwaps)
          return null;

        int heightTip = Node.NetworkBToken.BlockchainBToken.GetHeight();
        int heightBitcoinTip = Node.NetworkBitcoin.Blockchain.GetHeight();

        return atomicSwaps.Select(s =>
        {
          int heightCreditRefund = s.atomicSwap.HeightCreated + BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_REFUND;

          Dictionary<string, object> atomicSwap = new()
          {
            ["iDAtomicSwap"] = s.atomicSwap.ID.ToHexString(),
            ["value"] = s.atomicSwap.Value,
            ["amountBitcoin"] = s.atomicSwap.AmountBitcoin,
            ["address"] = s.atomicSwap.IDAccountRefund.BinaryToBase58Check(),
            ["countBlocksReservationExpires"] = s.atomicSwap.CountBlocksReservationExpires,
            ["heightCreated"] = s.atomicSwap.HeightCreated,
            ["isOpen"] = s.reservation == null && s.payment == null && heightTip + 2 < heightCreditRefund,
            ["isPaid"] = s.payment != null,
            ["isReleased"] = s.isFinished && s.payment != null,
            ["isRefunded"] = s.isFinished && s.payment == null,
            ["isPaymentSent"] = Node.MinerBToken.AnchorerParent.IsPaymentSent(s.atomicSwap.ID)
          };

          if (s.payment == null && !s.isFinished)
            atomicSwap["heightRefund"] = Math.Max(heightCreditRefund - 1, heightTip + (s.reservation?.heightBitcoinDeadline - heightBitcoinTip ?? 1));

          if (s.reservation is (byte[] iDAccountReceive, int heightBitcoinDeadline))
          {
            atomicSwap["addressReceive"] = iDAccountReceive.BinaryToBase58Check();
            atomicSwap["heightBitcoinReservation"] = heightBitcoinDeadline - s.atomicSwap.CountBlocksReservationExpires;
            atomicSwap["heightBitcoinDeadline"] = heightBitcoinDeadline;
          }

          if (s.payment is (byte[] iDAccountReceivePaid, int heightBitcoinPayment))
          {
            atomicSwap["addressReceive"] = iDAccountReceivePaid.BinaryToBase58Check();
            atomicSwap["heightBitcoinPayment"] = heightBitcoinPayment;
          }

          return atomicSwap;
        }).ToList();
      });
    }

    async Task<Dictionary<string, object>> GetAccount(byte[] iDAccount)
    {
      if (await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.NetworkBToken.BlockchainBToken.GetAccount(iDAccount)) is not BlockchainBToken.Account account)
        return null;

      return new Dictionary<string, object>
      {
        ["heightAccountCreated"] = account.HeightAccountCreated,
        ["nonce"] = account.Nonce
      };
    }

    async Task<Dictionary<string, object>> GetTXsAccount(byte[] iDAccount, int height)
    {
      if (await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.NetworkBToken.BlockchainBToken.GetBlockTXsAccount(iDAccount, height)) is not Block block)
        return null;

      return new Dictionary<string, object>
      {
        ["hashBlock"] = Convert.ToHexString(block.Header.Hash),
        ["hashPrevious"] = Convert.ToHexString(block.Header.HashPrevious),
        ["tXs"] = block.TXs.Cast<BlockchainBToken.TXBToken>().Select(t => new Dictionary<string, object>
        {
          ["hash"] = Convert.ToHexString(t.Hash),
          ["addressSource"] = t.IDAccountSource.BinaryToBase58Check(),
          ["fee"] = t.Fee,
          ["outputs"] = t.TXOutputs.OfType<TXOutputP2PKH>().Select(o => new Dictionary<string, object>
          {
            ["address"] = o.IDAccount.BinaryToBase58Check(),
            ["value"] = o.Value
          }).ToList()
        }).ToList()
      };
    }

    async Task<Dictionary<string, object>> GetBalanceAccount(byte[] iDAccount)
    {
      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (Node.NetworkBToken.BlockchainBToken.GetBalanceAccount(iDAccount) is not long balance
          || Node.NetworkBToken.BlockchainBToken.GetRent(iDAccount) is not (long rentCharged, int heightSweepNext, long rentSweepNext))
          return null;

        return new Dictionary<string, object>
        {
          ["balance"] = balance,
          ["valueIncomingPending"] = Node.NetworkBToken.BlockchainBToken.GetValueIncomingPending(iDAccount),
          ["rentCharged"] = rentCharged,
          ["heightSweepNext"] = heightSweepNext,
          ["rentSweepNext"] = rentSweepNext
        };
      });
    }

    internal async Task SubmitTXBTokenSigned(byte[] tXUnsigned, byte[] signature)
    {
      byte[] tXRaw = [.. tXUnsigned, (byte)signature.Length, .. signature];

      try
      {
        await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.NetworkBToken.SendTX(tXRaw));
      }
      catch (ProtocolException exception)
      {
        throw new ProtocolException(exception.Message, "tXUnsigned", "signature");
      }
    }
  }
}
