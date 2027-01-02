using System.Net;
using System.Text.Json;

namespace BTokenCore;

public partial class Node
{
  internal class RPCServer
  {
    Node Node;
    RecordTransitions Transitions;


    public RPCServer(Node node)
    {
      Node = node;
      Transitions = new([node.NetworkBitcoin.Blockchain, node.NetworkBToken.Blockchain]);
    }

    public async Task Start(int port)
    {
      HttpListener httpListener = new();
      httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
      httpListener.Start();

      while (true)
      {
        HttpListenerContext context = await httpListener.GetContextAsync().ConfigureAwait(false);

        if (context.Request.HttpMethod == "POST" && context.Request.Headers["Origin"] == null)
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

    internal async Task<byte[]> Respond(byte[] message)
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
              ReadIDsAccount(parameters, "addresses"),
              ReadWallet(parameters)).ConfigureAwait(false);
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
              parameters.TryGetProperty("countBlocksRefund", out _) ? ReadInt32(parameters, "countBlocksRefund") : BlockchainBToken.TXOutputAtomicSwap.COUNT_BLOCKS_REFUND_MAX,
              parameters.TryGetProperty("iDCustomToken", out _) ? ReadIDCustomToken(parameters) : null).ConfigureAwait(false);
            break;

          case "createTXCustomTokenUnsigned":
            bool isAccepted = IsFirstParameterGiven(parameters, "keyPublicReceive", "address");

            result = await CreateTXCustomTokenUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadIDCustomToken(parameters),
              isAccepted ? null : ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "amount"),
              isAccepted ? ReadBytesHex(parameters, "keyPublicReceive") : null,
              isAccepted ? ReadInt32(parameters, "heightDeadline") : 0,
              isAccepted ? ReadBytesHex(parameters, "signatureReceive") : null).ConfigureAwait(false);
            break;

          case "createAcceptanceCustomTokenUnsigned":
            result = CreateAcceptanceCustomTokenUnsigned(
              ReadIDCustomToken(parameters),
              ReadInt32(parameters, "heightDeadline"));
            break;

          case "createTXCustomTokenOfferUnsigned":
            result = await CreateTXCustomTokenOfferUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadIDCustomToken(parameters),
              ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "amount")).ConfigureAwait(false);
            break;

          case "createTXCustomTokenMintUnsigned":
            result = await CreateTXCustomTokenMintUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadIDCustomToken(parameters),
              ReadInt64(parameters, "amount")).ConfigureAwait(false);
            break;

          case "createTXCustomTokenDeletionUnsigned":
            result = await CreateTXCustomTokenDeletionUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadIDCustomToken(parameters),
              ReadIDAccountOrAtomicSwap(parameters),
              parameters.TryGetProperty("reason", out _) ? ReadString(parameters, "reason") : null).ConfigureAwait(false);
            break;

          case "createTXCustomTokenAcceptanceUnsigned":
            bool isOffer = parameters.TryGetProperty("address", out _) || parameters.TryGetProperty("amount", out _);

            result = await CreateTXCustomTokenAcceptanceUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadIDCustomToken(parameters),
              ReadBool(parameters, "isRevocation"),
              isOffer ? ReadIDAccount(parameters, "address") : null,
              isOffer ? ReadInt64(parameters, "amount") : 0).ConfigureAwait(false);
            break;

          case "createTXCustomTokenCreationUnsigned":
            result = await CreateTXCustomTokenCreationUnsigned(
              ReadBytesHex(parameters, "keyPublic"),
              ReadInt64(parameters, "fee"),
              ReadString(parameters, "name"),
              ReadBytesHex(parameters, "hashContract"),
              parameters.TryGetProperty("isTransferOnlyToIssuer", out _) && ReadBool(parameters, "isTransferOnlyToIssuer"),
              BlockchainBToken.Issuance.NAMES_FIELD.Select(n => ReadBytesTextOptional(parameters, n)).ToList()).ConfigureAwait(false);
            break;

          case "getNameCustomToken":
            result = IsFirstParameterGiven(parameters, "name", "iDCustomToken")
              ? await GetNameCustomToken(b => b.GetIssuanceByName(ReadString(parameters, "name"))).ConfigureAwait(false)
              : await GetNameCustomToken(b => b.GetIssuanceByIDCustomToken(ReadIDCustomToken(parameters))).ConfigureAwait(false);
            break;

          case "submitTXBTokenSigned":
            await SubmitTXBTokenSigned(
              ReadBytesHex(parameters, "tXUnsigned"),
              ReadBytesHex(parameters, "signature")).ConfigureAwait(false);
            break;

          case "trackAddresses":
            await TrackAddresses(
              ReadIDsAccount(parameters, "addresses"),
              ReadBool(parameters, "isResync")).ConfigureAwait(false);
            break;

          case "withdrawBitcoin":
            result = await WithdrawBitcoin(
              ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "fee"),
              ReadWallet(parameters)).ConfigureAwait(false);
            break;

          case "reserveAtomicSwap":
            result = await ReserveAtomicSwap(
              ReadIDAtomicSwap(parameters),
              ReadIDAccount(parameters, "addressReceive"),
              ReadInt64(parameters, "fee"),
              ReadWallet(parameters)).ConfigureAwait(false);
            break;

          case "payAtomicSwap":
            result = await PayAtomicSwap(
              ReadIDAtomicSwap(parameters),
              ReadIDAccount(parameters, "addressReceive"),
              ReadIDAccount(parameters, "address"),
              ReadInt64(parameters, "amountBitcoin"),
              ReadInt64(parameters, "feeMax"),
              ReadWallet(parameters)).ConfigureAwait(false);
            break;

          case "resumePayments":
            await ResumePayments(ReadWallet(parameters)).ConfigureAwait(false);
            break;

          case "getAccount":
            result = await GetAccount(ReadIDAccount(parameters, "address")).ConfigureAwait(false);
            break;

          case "getAtomicSwaps":
            result = parameters.ValueKind != JsonValueKind.Object || !parameters.EnumerateObject().Any()
              ? await GetAtomicSwaps([], isAll: true, isBToken: false, null, null).ConfigureAwait(false)
              : await GetAtomicSwaps(
                ReadIDsAccountUnique(parameters),
                isAll: false,
                IsFirstParameterGiven(parameters, "isBToken", "iDCustomToken", "name") && ReadBool(parameters, "isBToken"),
                IsFirstParameterGiven(parameters, "iDCustomToken", "name") ? ReadIDCustomToken(parameters) : null,
                parameters.TryGetProperty("name", out _) ? ReadString(parameters, "name") : null).ConfigureAwait(false);
            break;

          case "getBalanceAccount":
            result = await GetBalanceAccount(ReadIDAccount(parameters, "address")).ConfigureAwait(false);
            break;

          case "getAccountsExpired":
            result = await GetAccountsExpired(ReadIDCustomToken(parameters)).ConfigureAwait(false);
            break;

          case "setInbound":
            Node.NetworkBToken.SetInboundNextStart(
              ReadBool(parameters, "isEnabled"),
              ReadInt32(parameters, "countBoxes"));
            break;

          case "setPriceInbound":
            await Node.NetworkBToken.SetPriceInbound(
              ReadInt64(parameters, "price"),
              parameters.TryGetProperty("address", out _) ? ReadIDAccount(parameters, "address") : null).ConfigureAwait(false);
            break;

          case "startPaying":
            await Node.NetworkBToken.StartPaying(
              ReadInt64(parameters, "budget"),
              ReadIDAccount(parameters, "address"),
              ReadWallet(parameters)).ConfigureAwait(false);
            break;

          case "stopPaying":
            await Node.NetworkBToken.StopPaying().ConfigureAwait(false);
            break;

          case "getSnapshotState":
            result = await GetSnapshotState(
              ReadInt32(parameters, "secondsAgeMax"),
              ReadInt32(parameters, "countTXsPool"),
              parameters.TryGetProperty("addresses", out _) ? ReadIDsAccountUnique(parameters) : []).ConfigureAwait(false);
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

    static byte[] ReadBytesTextOptional(JsonElement element, string property)
    {
      if (!element.TryGetProperty(property, out _))
        return [];

      try
      {
        return BlockchainBToken.Issuance.EncodingStrict.GetBytes(ReadString(element, property));
      }
      catch (InvalidOperationException)
      {
        throw new ProtocolException($"The parameter {property} is not a valid Unicode text.", property);
      }
    }

    static byte[] ReadIDAtomicSwap(JsonElement element)
    {
      byte[] iDAtomicSwap = ReadBytesHex(element, "iDAtomicSwap");

      if (iDAtomicSwap.Length != Crypto.LENGTH_HASH160)
        throw new ProtocolException($"The parameter iDAtomicSwap must have {Crypto.LENGTH_HASH160} bytes.", "iDAtomicSwap");

      Array.Reverse(iDAtomicSwap);

      return iDAtomicSwap;
    }

    static byte[] ReadIDAccountOrAtomicSwap(JsonElement element)
    {
      return IsFirstParameterGiven(element, "iDAtomicSwap", "address")
        ? ReadIDAtomicSwap(element)
        : ReadIDAccount(element, "address");
    }

    static bool IsFirstParameterGiven(JsonElement element, string propertyFirst, params string[] propertiesOther)
    {
      bool isFirstGiven = element.TryGetProperty(propertyFirst, out _);

      if (isFirstGiven && propertiesOther.FirstOrDefault(p => element.TryGetProperty(p, out _)) is string propertyOther)
        throw new ProtocolException($"Only one of the parameters {propertyFirst} and {propertyOther} is allowed.", propertyFirst, propertyOther);

      return isFirstGiven;
    }

    static byte[] ReadIDAccount(JsonElement element, string property, string prefix = "")
    {
      return ReadBase58Check(element, property, prefix, Crypto.Base58CheckToBinary);
    }

    static List<byte[]> ReadIDsAccount(JsonElement element, string property)
    {
      return ReadStrings(element, property).Select(a => DecodeBase58Check(a, property, Crypto.Base58CheckToBinary)).ToList();
    }

    static HashSet<byte[]> ReadIDsAccountUnique(JsonElement element)
    {
      return new(ReadIDsAccount(element, "addresses"), new EqualityComparerByteArray());
    }

    static Wallet ReadWallet(JsonElement element)
    {
      try
      {
        return new(ReadStrings(element, "keysPrivate"));
      }
      catch (Exception exception) when (exception is FormatException or ArgumentException)
      {
        throw new ProtocolException("The parameter keysPrivate contains an entry that is no private key.", "keysPrivate");
      }
    }

    static byte[] ReadIDCustomToken(JsonElement element)
    {
      return ReadBase58Check(element, "iDCustomToken", "", Crypto.DecodeIDCustomToken);
    }

    static byte[] ReadBase58Check(JsonElement element, string property, string prefix, Func<string, byte[]> decode)
    {
      return DecodeBase58Check(ReadString(element, property, prefix), prefix + property, decode);
    }

    static byte[] DecodeBase58Check(string text, string name, Func<string, byte[]> decode)
    {
      try
      {
        return decode(text);
      }
      catch (FormatException exception)
      {
        throw new ProtocolException(exception.Message, name);
      }
    }

    async Task StartMining(long budget, List<byte[]> iDsAccountReward, Wallet wallet)
    {
      if (iDsAccountReward.Count == 0)
        throw new ProtocolException("The parameter addresses is empty.", "addresses");

      await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.MinerBToken.StartMining(budget, iDsAccountReward, wallet));
    }

    async Task StopMining()
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.MinerBToken.StopMining(null));
    }

    async Task<Dictionary<string, object>> GetSnapshotState(int secondsAgeMax, int countTXsPool, HashSet<byte[]> iDsAccount)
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
        ["outboundBToken"] = await Node.NetworkBToken.GetSnapshotOutbound().ConfigureAwait(false),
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
          snapshotBitcoin["anchorer"] = Node.MinerBToken.AnchorerParent.GetSnapshotState(iDsAccount);
          snapshotBitcoin["paymentsWithoutKey"] = Node.SettlerBitcoin.GetSnapshotPaymentsWithoutKey();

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

    async Task<Dictionary<string, object>> CreateTXAtomicSwapUnsigned(byte[] keyPublic, long fee, long value, long amountBitcoin, int countBlocksRefund, byte[] iDCustomToken)
    {
      BlockchainBToken.TXOutputAtomicSwap tXOutputAtomicSwap = new()
      {
        Value = iDCustomToken == null ? value : 0,
        AmountBitcoin = amountBitcoin,
        CountBlocksRefund = countBlocksRefund,
        IDCustomToken = iDCustomToken,
        Amount = iDCustomToken == null ? 0 : value
      };

      tXOutputAtomicSwap.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputAtomicSwap]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenUnsigned(byte[] keyPublic, long fee, byte[] iDCustomToken, byte[] iDAccount, long amount, byte[] keyPublicReceive, int heightDeadline, byte[] signatureReceive)
    {
      BlockchainBToken.TXOutputCustomToken tXOutputCustomToken = new()
      {
        IDCustomToken = iDCustomToken,
        IDAccount = iDAccount,
        Amount = amount,
        KeyPublicReceive = keyPublicReceive,
        HeightDeadline = heightDeadline,
        SignatureReceive = signatureReceive
      };

      tXOutputCustomToken.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomToken]).ConfigureAwait(false);
    }

    Dictionary<string, object> CreateAcceptanceCustomTokenUnsigned(byte[] iDCustomToken, int heightDeadline)
    {
      return new Dictionary<string, object>
      {
        ["dataToBeSigned"] = Convert.ToHexString(BlockchainBToken.TXOutputCustomToken.CreateMessageAcceptance(Node.NetworkBToken.BlockchainBToken.IDToken, iDCustomToken, heightDeadline))
      };
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenOfferUnsigned(byte[] keyPublic, long fee, byte[] iDCustomToken, byte[] iDAccount, long amount)
    {
      BlockchainBToken.TXOutputCustomTokenOffer tXOutputCustomTokenOffer = new()
      {
        IDCustomToken = iDCustomToken,
        IDAccount = iDAccount,
        Amount = amount
      };

      tXOutputCustomTokenOffer.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomTokenOffer]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenMintUnsigned(byte[] keyPublic, long fee, byte[] iDCustomToken, long amount)
    {
      BlockchainBToken.TXOutputCustomTokenMint tXOutputCustomTokenMint = new()
      {
        IDCustomToken = iDCustomToken,
        Amount = amount
      };

      tXOutputCustomTokenMint.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomTokenMint]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenDeletionUnsigned(byte[] keyPublic, long fee, byte[] iDCustomToken, byte[] iDAccountOrAtomicSwap, string reason)
    {
      if (reason?.Length > BlockchainBToken.TXOutputCustomTokenDeletion.LENGTH_MAX_REASON)
        throw new ProtocolException($"The reason must have at most {BlockchainBToken.TXOutputCustomTokenDeletion.LENGTH_MAX_REASON} characters.", "reason");

      BlockchainBToken.TXOutputCustomTokenDeletion tXOutputCustomTokenDeletion = new()
      {
        IDCustomToken = iDCustomToken,
        IDAccountOrAtomicSwap = iDAccountOrAtomicSwap,
        Reason = reason
      };

      tXOutputCustomTokenDeletion.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomTokenDeletion]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenAcceptanceUnsigned(byte[] keyPublic, long fee, byte[] iDCustomToken, bool isRevocation, byte[] iDAccountOffering, long amount)
    {
      if (isRevocation && iDAccountOffering != null)
        throw new ProtocolException("A revocation accepts no offer.", "isRevocation", "address");

      BlockchainBToken.TXOutputCustomTokenAcceptance tXOutputCustomTokenAcceptance = new()
      {
        IDCustomToken = iDCustomToken,
        IsRevocation = isRevocation,
        IDAccountOffering = iDAccountOffering,
        Amount = amount
      };

      tXOutputCustomTokenAcceptance.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomTokenAcceptance]).ConfigureAwait(false);
    }

    async Task<Dictionary<string, object>> CreateTXCustomTokenCreationUnsigned(byte[] keyPublic, long fee, string name, byte[] hashContract, bool isTransferOnlyToIssuer, List<byte[]> fields)
    {
      BlockchainBToken.TXOutputCustomTokenCreation tXOutputCustomTokenCreation = new()
      {
        Issuance = new(Crypto.ComputeHash160(keyPublic), hashContract, name, isTransferOnlyToIssuer, fields)
      };

      tXOutputCustomTokenCreation.Serialize();

      return await CreateTXBTokenUnsigned(keyPublic, fee, [tXOutputCustomTokenCreation]).ConfigureAwait(false);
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

    async Task TrackAddresses(List<byte[]> iDsAccount, bool isResync)
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (isResync && Node.SettlerBitcoin.IsPaymentWaiting())
          throw new ProtocolException("The chains cannot be synchronized again while a payment for an atomic swap waits for its confirmation.", "isResync");

        Node.WalletBitcoin.TrackAccounts(iDsAccount, isResync);
      });
    }

    async Task<Dictionary<string, object>> WithdrawBitcoin(byte[] iDAccount, long fee, Wallet wallet)
    {
      BlockchainBitcoin.TXBitcoin tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        Node.WalletBitcoin.CheckSynchronized();
        Node.MinerBToken.StopMining(null);

        return Node.WithdrawerBitcoin.CreateTXWithdrawal(iDAccount, fee, wallet);
      });

      return new Dictionary<string, object>
      {
        ["hash"] = tX.Hash.ToHexString(),
        ["value"] = tX.GetValueOutputs(),
        ["fee"] = tX.Fee
      };
    }

    async Task<Dictionary<string, object>> ReserveAtomicSwap(byte[] iDAtomicSwap, byte[] iDAccountReceive, long fee, Wallet wallet)
    {
      BlockchainBitcoin.TXBitcoin tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        Node.WalletBitcoin.CheckSynchronized();

        return Node.SettlerBitcoin.CreateTXSettlement(iDAtomicSwap, iDAccountReceive, null, 0, fee, 0, wallet);
      });

      return new Dictionary<string, object>
      {
        ["hash"] = tX.Hash.ToHexString()
      };
    }

    async Task<Dictionary<string, object>> PayAtomicSwap(byte[] iDAtomicSwap, byte[] iDAccountReceive, byte[] iDAccountPaid, long amountPaid, long feeMax, Wallet wallet)
    {
      BlockchainBitcoin.TXBitcoin tX = await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (Node.WalletBitcoin.IsResyncRequested())
          throw new ProtocolException("The chains are synchronized again at the next start, so no payment for an atomic swap is possible until then.");

        Node.WalletBitcoin.CheckSynchronized();

        if (Node.SettlerBitcoin.IsPaymentSent(iDAtomicSwap))
          throw new ProtocolException($"A payment for the atomic swap {iDAtomicSwap.ToHexString()} is already on its way.", "iDAtomicSwap");

        if (Node.NetworkBToken.BlockchainBToken.AtomicSwaps.GetHeightBitcoinDeadline(iDAtomicSwap, iDAccountReceive) is not int heightBitcoinDeadline)
          throw new ProtocolException($"No reservation of the atomic swap {iDAtomicSwap.ToHexString()} with the address {iDAccountReceive.BinaryToBase58Check()} runs.", "addressReceive");

        if (heightBitcoinDeadline <= Node.NetworkBitcoin.Blockchain.GetHeight())
          throw new ProtocolException($"No Bitcoin block is left to pay the atomic swap {iDAtomicSwap.ToHexString()}.", "iDAtomicSwap");

        return Node.SettlerBitcoin.CreateTXSettlement(iDAtomicSwap, iDAccountReceive, iDAccountPaid, amountPaid, feeMax, heightBitcoinDeadline, wallet);
      });

      return new Dictionary<string, object>
      {
        ["hash"] = tX.Hash.ToHexString()
      };
    }

    async Task ResumePayments(Wallet wallet)
    {
      await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.SettlerBitcoin.ResumePayments(wallet));
    }

    async Task<Dictionary<string, object>> GetNameCustomToken(Func<BlockchainBToken, (byte[] iDAccount, BlockchainBToken.Issuance issuance)?> getIssuance)
    {
      if (await Node.NetworkBToken.BlockchainBToken.RunLocked(() => getIssuance(Node.NetworkBToken.BlockchainBToken)) is not (byte[] iDAccount, BlockchainBToken.Issuance issuance))
        return null;

      Dictionary<string, object> snapshot = new()
      {
        ["iDCustomToken"] = issuance.IDCustomToken.EncodeIDCustomToken(),
        ["address"] = iDAccount.BinaryToBase58Check()
      };

      issuance.AddSnapshotState(snapshot);

      return snapshot;
    }

    List<Dictionary<string, object>> AddNames(List<Dictionary<string, object>> snapshots)
    {
      foreach (Dictionary<string, object> snapshot in snapshots)
        if (snapshot.TryGetValue("iDCustomToken", out object iDCustomToken)
          && Node.NetworkBToken.BlockchainBToken.GetIssuanceByIDCustomToken(Crypto.DecodeIDCustomToken((string)iDCustomToken)) is (_, BlockchainBToken.Issuance issuance))
          issuance.AddSnapshotState(snapshot);

      return snapshots;
    }

    async Task<List<Dictionary<string, object>>> GetAtomicSwaps(HashSet<byte[]> iDsAccountOwn, bool isAll, bool isBToken, byte[] iDCustomToken, string name)
    {
      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (name != null)
          iDCustomToken = Node.NetworkBToken.BlockchainBToken.GetIssuanceByName(name)?.issuance.IDCustomToken;

        List<Dictionary<string, object>> atomicSwaps = Node.NetworkBToken.BlockchainBToken.AtomicSwaps.GetSnapshotState(
          s => isAll || (s.IDCustomToken == null ? isBToken : s.IDCustomToken.IsAllBytesEqual(iDCustomToken)),
          iDsAccountOwn,
          Node.SettlerBitcoin.LoadIDsAtomicSwap());

        foreach (Dictionary<string, object> atomicSwap in AddNames(atomicSwaps ?? []))
        {
          byte[] iDAtomicSwap = ((string)atomicSwap["iDAtomicSwap"]).ToBinary();

          bool isPaymentSent = Node.SettlerBitcoin.IsPaymentSent(iDAtomicSwap);

          atomicSwap["isPaymentSent"] = isPaymentSent;

          string reasonPaymentCancelled = Node.SettlerBitcoin.GetReasonPaymentCancelled(iDAtomicSwap);

          atomicSwap["isPaymentCancelled"] = reasonPaymentCancelled != null;

          if (reasonPaymentCancelled != null)
            atomicSwap["reasonPaymentCancelled"] = reasonPaymentCancelled;

          if (Node.SettlerBitcoin.GetFeesPayment(iDAtomicSwap) is (long feePayment, var feePaymentNext, long feePaymentMax))
          {
            atomicSwap["feePayment"] = feePayment;
            atomicSwap["feePaymentMax"] = feePaymentMax;

            if (feePaymentNext != null)
              atomicSwap["feePaymentNext"] = feePaymentNext;
          }

          if (!isPaymentSent
            && atomicSwap.TryGetValue("heightBitcoinDeadline", out object heightBitcoinDeadline)
            && iDsAccountOwn.Contains(((string)atomicSwap["addressReceive"]).Base58CheckToBinary()))
          {
            (long? feePaymentLow, long? feePaymentHigh) = Node.SettlerBitcoin.GetLimitsFeePayment((long)atomicSwap["amountBitcoin"], (int)heightBitcoinDeadline, iDsAccountOwn);

            if (feePaymentLow != null)
              atomicSwap["feePaymentLow"] = feePaymentLow;

            if (feePaymentHigh != null)
              atomicSwap["feePaymentHigh"] = feePaymentHigh;
          }

          if ((bool)atomicSwap["isOpen"] && Node.SettlerBitcoin.GetFeeReservationHigh() is long feeReservationHigh)
            atomicSwap["feeReservationHigh"] = feeReservationHigh;
        }

        return atomicSwaps;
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

    async Task<Dictionary<string, object>> GetBalanceAccount(byte[] iDAccount)
    {
      return await Node.NetworkBToken.BlockchainBToken.RunLocked(() =>
      {
        if (Node.NetworkBToken.BlockchainBToken.GetAccountPending(iDAccount) is not BlockchainBToken.Account account
          || Node.NetworkBToken.BlockchainBToken.GetRent(iDAccount) is not (long rentCharged, int heightSweepNext, long rentSweepNext))
          return null;

        BlockchainBToken.Account accountConfirmed = Node.NetworkBToken.BlockchainBToken.GetAccount(iDAccount);
        List<Dictionary<string, object>> customTokens = AddNames(account.CustomTokens.GetSnapshotState());

        foreach (Dictionary<string, object> customToken in customTokens)
          customToken["isConfirmed"] = account.Nonce - accountConfirmed?.Nonce < 2
            && accountConfirmed.CustomTokens.GetSnapshotState().Any(c => c["iDCustomToken"].Equals(customToken["iDCustomToken"]));

        List<Dictionary<string, object>> issuances = new();

        foreach (BlockchainBToken.Issuance issuance in account.CustomTokens.Issuances)
        {
          Dictionary<string, object> snapshotIssuance = new()
          {
            ["iDCustomToken"] = issuance.IDCustomToken.EncodeIDCustomToken(),
            ["circulation"] = Node.NetworkBToken.BlockchainBToken.GetCirculation(issuance.IDCustomToken),
            ["isConfirmed"] = accountConfirmed != null && accountConfirmed.CustomTokens.IsIssuing(issuance.IDCustomToken)
          };

          issuance.AddSnapshotState(snapshotIssuance);
          issuances.Add(snapshotIssuance);
        }

        return new Dictionary<string, object>
        {
          ["balance"] = account.Balance,
          ["issuances"] = issuances,
          ["customTokens"] = customTokens,
          ["offers"] = AddNames(account.CustomTokens.GetSnapshotOffers()),
          ["offersReceived"] = AddNames(Node.NetworkBToken.BlockchainBToken.GetOffersReceived(iDAccount)
            .Select(o => BlockchainBToken.CustomTokens.CreateSnapshotOffer(o.iDCustomToken, o.iDAccount, o.amount)).ToList()),
          ["deletions"] = AddNames(Node.NetworkBToken.BlockchainBToken.GetDeletions(iDAccount).Select(d => d.GetSnapshotState()).ToList()),
          ["valueIncomingPending"] = Node.NetworkBToken.BlockchainBToken.GetValueIncomingPending(iDAccount),
          ["canReceive"] = Node.NetworkBToken.BlockchainBToken.CanReceive(iDAccount),
          ["rentCharged"] = rentCharged,
          ["heightSweepNext"] = heightSweepNext,
          ["rentSweepNext"] = rentSweepNext
        };
      });
    }

    async Task<Dictionary<string, object>> GetAccountsExpired(byte[] iDCustomToken)
    {
      if (await Node.NetworkBToken.BlockchainBToken.RunLocked(() => Node.NetworkBToken.BlockchainBToken.GetAccountsExpired(iDCustomToken)) is not (var accountsExpired, int heightCompleteFrom))
        return null;

      return new Dictionary<string, object>
      {
        ["heightCompleteFrom"] = heightCompleteFrom,
        ["accountsExpired"] = accountsExpired.Select(a => new Dictionary<string, object>
        {
          ["height"] = a.height,
          ["address"] = a.iDAccount.BinaryToBase58Check(),
          ["amount"] = a.amount
        }).ToList()
      };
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
