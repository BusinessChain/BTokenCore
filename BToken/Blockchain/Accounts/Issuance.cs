using LiteDB;
using System.Text;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class Issuance
  {
    const int LENGTH_MAX_NAME = 16;
    const int LENGTH_MAX_FIELDS = 500;
    const int COUNT_FIELDS = 4;
    internal const int LENGTH_ISSUANCE = Crypto.LENGTH_HASH256 + LENGTH_MAX_NAME + 1 + COUNT_FIELDS * sizeof(ushort);
    internal const int LENGTH_ISSUANCE_MAX = LENGTH_ISSUANCE + LENGTH_MAX_FIELDS;

    internal static readonly string[] NAMES_FIELD = ["issuer", "deliverable", "size", "deliveryPeriod"];

    internal static readonly UTF8Encoding EncodingStrict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [BsonField]
    internal byte[] BytesName;

    [BsonField]
    internal byte[] HashContract;

    [BsonField]
    internal bool IsTransferOnlyToIssuer;

    [BsonField]
    internal List<byte[]> Fields;

    [BsonField]
    internal byte[] IDCustomToken;


    internal Issuance() { }

    internal Issuance(byte[] iDAccount, byte[] hashContract, string name, bool isTransferOnlyToIssuer, List<byte[]> fields)
    {
      if (hashContract.Length != Crypto.LENGTH_HASH256)
        throw new ProtocolException($"The hash of the contract must have {Crypto.LENGTH_HASH256} bytes.", "hashContract");

      if (fields.Sum(f => f.Length) > LENGTH_MAX_FIELDS)
        throw new ProtocolException($"The fields {string.Join(", ", NAMES_FIELD)} must together have at most {LENGTH_MAX_FIELDS} bytes.", NAMES_FIELD);

      for (int i = 0; i < fields.Count; i += 1)
        try
        {
          EncodingStrict.GetCharCount(fields[i]);
        }
        catch (DecoderFallbackException)
        {
          throw new ProtocolException($"The field {NAMES_FIELD[i]} is not valid UTF-8.", NAMES_FIELD[i]);
        }

      BytesName = CreateBytesName(name);
      HashContract = hashContract;
      IsTransferOnlyToIssuer = isTransferOnlyToIssuer;
      Fields = fields;
      IDCustomToken = Crypto.ComputeHash160([.. iDAccount, .. GetBytes()]);
      IDCustomToken[^1] = (byte)(IDCustomToken[^1] & ~1 | (isTransferOnlyToIssuer ? 1 : 0));
    }

    internal static bool IsIDTransferOnlyToIssuer(byte[] iDCustomToken)
    {
      return (iDCustomToken[^1] & 1) == 1;
    }

    internal static Issuance Parse(byte[] iDAccount, byte[] buffer, ref int index)
    {
      byte[] hashContract = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH256);
      string name = Encoding.Latin1.GetString(buffer.ReadBytes(ref index, LENGTH_MAX_NAME)).TrimEnd('\0');

      byte byteTransferOnlyToIssuer = buffer.Read<byte>(ref index);

      if (byteTransferOnlyToIssuer > 1)
        throw new ProtocolException($"Byte {byteTransferOnlyToIssuer} after the name of custom token {name} is neither 0 nor 1.");

      List<byte[]> fields = new();

      for (int i = 0; i < COUNT_FIELDS; i += 1)
      {
        int lengthField = buffer.Read<ushort>(ref index);
        fields.Add(buffer.ReadBytes(ref index, lengthField));
      }

      return new Issuance(iDAccount, hashContract, name, byteTransferOnlyToIssuer == 1, fields);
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
      return [.. HashContract, .. BytesName, .. BitConverter.GetBytes(IsTransferOnlyToIssuer), .. Fields.SelectMany(f => (byte[])[.. BitConverter.GetBytes((ushort)f.Length), .. f])];
    }

    internal int GetLength()
    {
      return LENGTH_ISSUANCE + Fields.Sum(f => f.Length);
    }
  }
}
