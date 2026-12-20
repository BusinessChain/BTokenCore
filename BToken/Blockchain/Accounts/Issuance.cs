using LiteDB;
using System.Text;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal class Issuance
  {
    const int LENGTH_MAX_NAME = 16;
    internal const int LENGTH_ISSUANCE = Crypto.LENGTH_HASH256 + LENGTH_MAX_NAME;

    [BsonField]
    internal byte[] BytesName;

    [BsonField]
    internal byte[] HashContract;

    [BsonField]
    internal byte[] IDCustomToken;


    internal Issuance() { }

    internal Issuance(byte[] iDAccount, byte[] hashContract, string name)
    {
      if (hashContract.Length != Crypto.LENGTH_HASH256)
        throw new ProtocolException($"The hash of the contract must have {Crypto.LENGTH_HASH256} bytes.", "hashContract");

      BytesName = CreateBytesName(name);
      HashContract = hashContract;
      IDCustomToken = Crypto.ComputeHash160([.. iDAccount, .. GetBytes()]);
    }

    internal static Issuance Parse(byte[] iDAccount, byte[] buffer, ref int index)
    {
      byte[] hashContract = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH256);
      string name = Encoding.Latin1.GetString(buffer.ReadBytes(ref index, LENGTH_MAX_NAME)).TrimEnd('\0');

      return new Issuance(iDAccount, hashContract, name);
    }

    internal static byte[] CreateBytesName(string name)
    {
      if (name.Length < 1 || name.Length > LENGTH_MAX_NAME || !name.All(char.IsAsciiLetterOrDigit))
        throw new ProtocolException($"The name {name} must have 1 to {LENGTH_MAX_NAME} characters, each a letter from A to Z, capital or lowercase, or a digit.", "name");

      return Encoding.ASCII.GetBytes(name.PadRight(LENGTH_MAX_NAME, '\0'));
    }

    internal string GetName()
    {
      return Encoding.ASCII.GetString(BytesName).TrimEnd('\0');
    }

    internal byte[] GetBytes()
    {
      return [.. HashContract, .. BytesName];
    }
  }
}
