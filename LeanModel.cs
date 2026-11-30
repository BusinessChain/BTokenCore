using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BTokenCore;

internal static class LeanModel
{
  const string NAME_LIBRARY = "BTokenModel";

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate void ComputeHashNative(IntPtr data, nuint length, IntPtr hash);

  [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
  delegate int VerifySignatureNative(IntPtr message, nuint lengthMessage, IntPtr key, nuint lengthKey, IntPtr signature, nuint lengthSignature);

  static readonly ComputeHashNative SHA256Callback = ComputeSHA256;
  static readonly ComputeHashNative Hash160Callback = ComputeHash160;
  static readonly VerifySignatureNative VerifySignatureCallback = VerifySignature;

  [DllImport(NAME_LIBRARY, EntryPoint = "btoken_initialize", CallingConvention = CallingConvention.Cdecl)]
  static extern void Initialize(ComputeHashNative sha256, ComputeHashNative hash160, VerifySignatureNative verifySignature);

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

    Initialize(SHA256Callback, Hash160Callback, VerifySignatureCallback);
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
