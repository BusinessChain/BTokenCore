using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace BTokenCore;

internal static class LeanModel
{
  const string NAME_LIBRARY = "BTokenModel";
  const uint FUNCTION_CREATE_NODE = 5;
  const uint FUNCTION_HANDLE_EVENT = 6;

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate void ComputeHashNative(IntPtr data, nuint length, IntPtr hash);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate int VerifySignatureNative(IntPtr message, nuint lengthMessage, IntPtr key, nuint lengthKey, IntPtr signature, nuint lengthSignature);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate int AcceptNative(uint numberNode, IntPtr hashState, IntPtr hashHeader, uint height, IntPtr hashStateNext);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate void InstallAtNative(uint numberNode, IntPtr hashHeader, uint height, IntPtr hashState);

  static readonly ComputeHashNative SHA256Callback = ComputeSHA256;
  static readonly ComputeHashNative Hash160Callback = ComputeHash160;
  static readonly VerifySignatureNative VerifySignatureCallback = VerifySignature;
  static readonly AcceptNative AcceptCallback = Accept;
  static readonly InstallAtNative InstallAtCallback = InstallAt;

  static readonly Dictionary<uint, BlockchainBToken> BlockchainsByNumberNode = new();

  [DllImport(NAME_LIBRARY, EntryPoint = "btoken_initialize", CallingConvention = CallingConvention.Cdecl)]
  static extern void Initialize(ComputeHashNative sha256, ComputeHashNative hash160, VerifySignatureNative verifySignature, AcceptNative accept, InstallAtNative installAt);

  [DllImport(NAME_LIBRARY, EntryPoint = "btoken_call", CallingConvention = CallingConvention.Cdecl)]
  static extern int CallNative(uint function, byte[] request, nuint lengthRequest, out IntPtr response, out nuint lengthResponse);

  [DllImport(NAME_LIBRARY, EntryPoint = "btoken_free", CallingConvention = CallingConvention.Cdecl)]
  static extern void FreeNative(IntPtr response);


  static LeanModel()
  {
    string nameToolchain = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lean-toolchain")).Trim().Replace("/", "--").Replace(":", "---");
    string pathBinToolchain = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".elan", "toolchains", nameToolchain, "bin");
    string pathLibrary = Directory.GetFiles(AppContext.BaseDirectory, $"*{NAME_LIBRARY}*.dll").Single();

    Environment.SetEnvironmentVariable("PATH", pathBinToolchain + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));

    NativeLibrary.SetDllImportResolver(typeof(LeanModel).Assembly, (name, assembly, searchPath) =>
    {
      return name == NAME_LIBRARY ? NativeLibrary.Load(pathLibrary) : IntPtr.Zero;
    });

    Initialize(SHA256Callback, Hash160Callback, VerifySignatureCallback, AcceptCallback, InstallAtCallback);
  }

  internal static uint CreateNode(BlockchainBToken blockchain, byte[] hashRoot, byte[] iDToken)
  {
    uint numberNode = BitConverter.ToUInt32(CallNode(FUNCTION_CREATE_NODE, [.. hashRoot, .. iDToken]));

    BlockchainsByNumberNode.Add(numberNode, blockchain);

    return numberNode;
  }

  internal static (byte[] hash, int height) HandleEvent(uint numberNode, byte[] eventNode)
  {
    byte[] payload = CallNode(FUNCTION_HANDLE_EVENT, [.. BitConverter.GetBytes(numberNode), .. eventNode]);

    return (payload[..Crypto.LENGTH_HASH256], BitConverter.ToInt32(payload, Crypto.LENGTH_HASH256));
  }

  static byte[] CallNode(uint function, byte[] request)
  {
    byte[] response = Call(function, request);

    if (response[0] != 0)
      throw new InvalidOperationException($"Lean node failed in function {function}: {Encoding.UTF8.GetString(response, 1, response.Length - 1)}");

    return response[1..];
  }

  internal static byte[] Call(uint function, byte[] request)
  {
    CallNative(function, request, (nuint)request.Length, out IntPtr response, out nuint lengthResponse);

    try
    {
      return ReadBytes(response, lengthResponse);
    }
    finally
    {
      FreeNative(response);
    }
  }

  static byte[] ReadBytes(IntPtr pointer, nuint length)
  {
    byte[] bytes = new byte[(int)length];

    if (bytes.Length > 0)
      Marshal.Copy(pointer, bytes, 0, bytes.Length);

    return bytes;
  }

  static void ComputeSHA256(IntPtr data, nuint length, IntPtr hash)
  {
    Marshal.Copy(SHA256.HashData(ReadBytes(data, length)), 0, hash, 32);
  }

  static void ComputeHash160(IntPtr data, nuint length, IntPtr hash)
  {
    Marshal.Copy(Crypto.ComputeHash160(ReadBytes(data, length)), 0, hash, 20);
  }

  static int Accept(uint numberNode, IntPtr hashState, IntPtr hashHeader, uint height, IntPtr hashStateNext)
  {
    if (BlockchainsByNumberNode[numberNode].Accept(ReadBytes(hashHeader, Crypto.LENGTH_HASH256), (int)height) is not byte[] hashStateNextAccepted)
      return 0;

    Marshal.Copy(hashStateNextAccepted, 0, hashStateNext, Crypto.LENGTH_HASH256);
    return 1;
  }

  static void InstallAt(uint numberNode, IntPtr hashHeader, uint height, IntPtr hashState)
  {
    Marshal.Copy(BlockchainsByNumberNode[numberNode].InstallAt(ReadBytes(hashHeader, Crypto.LENGTH_HASH256), (int)height), 0, hashState, Crypto.LENGTH_HASH256);
  }

  static int VerifySignature(IntPtr message, nuint lengthMessage, IntPtr key, nuint lengthKey, IntPtr signature, nuint lengthSignature)
  {
    byte[] bytesMessage = ReadBytes(message, lengthMessage);

    try
    {
      return Crypto.VerifySignature(bytesMessage, 0, bytesMessage.Length, ReadBytes(key, lengthKey), ReadBytes(signature, lengthSignature)) ? 1 : 0;
    }
    catch (Exception)
    {
      return 0;
    }
  }
}
