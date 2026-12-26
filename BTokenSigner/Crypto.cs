using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Asn1.X9;

using System.Security.Cryptography;


namespace BTokenSigner;

public static class Crypto
{
  public const int LENGTH_HASH256 = 32;
  public const int LENGTH_HASH160 = 20;
  public const int LENGTH_KEY_PUBLIC_COMPRESSED = 33;
  public const int LENGTH_SIGNATURE_MAX = 72;
  const byte BYTE_LEADING_ADDRESS = 0x00;
  const byte BYTE_LEADING_ID_CUSTOM_TOKEN = 0x41;

  const string ALPHABET_BASE58 = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
  const int LENGTH_CHECKSUM_BASE58 = 4;
  const int LENGTH_KEY_PUBLIC_EXTENDED = 78;

  static readonly X9ECParameters CURVE_SECP256K1 = SecNamedCurves.GetByName("secp256k1");

  static readonly ECDomainParameters DOMAIN_SECP256K1 = new(
    CURVE_SECP256K1.Curve,
    CURVE_SECP256K1.G,
    CURVE_SECP256K1.N,
    CURVE_SECP256K1.H);

  public static bool VerifySignature(
    byte[] buffer,
    int startIndexMessage,
    int lengthMessage,
    byte[] keyPublic,
    byte[] signature)
  {
    ECPublicKeyParameters keyParameters;

    try
    {
      keyParameters = new(DOMAIN_SECP256K1.Curve.DecodePoint(keyPublic), DOMAIN_SECP256K1);
    }
    catch (Exception exception) when (exception is ArgumentException or FormatException)
    {
      return false;
    }

    ISigner signer = SignerUtilities.GetSigner("SHA-256withECDSA");

    signer.Init(false, keyParameters);
    signer.BlockUpdate(buffer, startIndexMessage, lengthMessage);

    return signer.VerifySignature(signature);
  }

  public static byte[] GetSignature(string keyPrivate, byte[] message)
  {
    ECPrivateKeyParameters keyParameters = new(new BigInteger(keyPrivate), DOMAIN_SECP256K1);

    ISigner signer = SignerUtilities.GetSigner("SHA-256withECDSA");

    while (true)
    {
      signer.Init(true, keyParameters);
      signer.BlockUpdate(message, 0, message.Length);

      byte[] signature = signer.GenerateSignature();

      if (signature[signature[3] + 5] > 32)
        continue;

      return signature;
    }
  }

  public static string GenerateKeyPrivate()
  {
    SecureRandom random = new();

    while (true)
    {
      BigInteger d = new(DOMAIN_SECP256K1.N.BitLength, random);

      if (d.SignValue > 0 && d.CompareTo(DOMAIN_SECP256K1.N) < 0)
        return d.ToString();
    }
  }

  public static byte[] GetKeyPublic(string keyPrivate)
  {
    var d = new BigInteger(keyPrivate);
    var q = DOMAIN_SECP256K1.G.Multiply(d);

    var keyParameters = new ECPublicKeyParameters(q, DOMAIN_SECP256K1);

    List<byte> keyPublic = keyParameters.Q.XCoord.GetEncoded().ToList();

    byte lastByteY = keyParameters.Q.YCoord.GetEncoded().Last();

    if ((lastByteY & 0x01) == 0x00)
      keyPublic.Insert(0, 0x02);
    else
      keyPublic.Insert(0, 0x03);

    return keyPublic.ToArray();
  }

  public static byte[] GetHash160KeyPublic(string keyPrivate)
  {
    return ComputeHash160(GetKeyPublic(keyPrivate));
  }

  public static byte[] ComputeHash160(byte[] data)
  {
    byte[] hash160 = new byte[LENGTH_HASH160];

    var hashSHA256 = SHA256.HashData(data);

    RipeMD160Digest RIPEMD160 = new();
    RIPEMD160.BlockUpdate(hashSHA256, 0, hashSHA256.Length);
    RIPEMD160.DoFinal(hash160, 0);

    return hash160;
  }

  public static byte[] ComputeHash256(ReadOnlySpan<byte> data)
  {
    return SHA256.HashData(SHA256.HashData(data));
  }

  public static string BinaryToBase58Check(this byte[] byteArray)
  {
    return EncodeBase58Check([BYTE_LEADING_ADDRESS, .. byteArray]);
  }

  public static string EncodeIDCustomToken(this byte[] iDCustomToken)
  {
    return EncodeBase58Check([BYTE_LEADING_ID_CUSTOM_TOKEN, .. iDCustomToken]);
  }

  public static string EncodeKeyPublicExtended(byte[] chainCode, byte[] keyPublic)
  {
    return EncodeBase58Check([0x04, 0x88, 0xB2, 0x1E, .. new byte[9], .. chainCode, .. keyPublic]);
  }

  static string EncodeBase58Check(byte[] payload)
  {
    byte[] ba = [.. payload, .. ComputeHash256(payload).AsSpan(0, LENGTH_CHECKSUM_BASE58)];

    BigInteger addrremain = new(1, ba);
    BigInteger big0 = new("0");
    BigInteger big58 = new("58");

    string rv = "";

    while (addrremain.CompareTo(big0) > 0)
    {
      int d = Convert.ToInt32(addrremain.Mod(big58).ToString());
      addrremain = addrremain.Divide(big58);
      rv = ALPHABET_BASE58.Substring(d, 1) + rv;
    }

    foreach (byte b in ba)
    {
      if (b != 0) break;
      rv = "1" + rv;
    }

    return rv;
  }

  static byte[] DecodeBase58Check(string text, int lengthPayload)
  {
    System.Numerics.BigInteger value = 0;

    foreach (char character in text)
    {
      int digit = ALPHABET_BASE58.IndexOf(character);

      if (digit < 0)
        throw new FormatException($"{text} contains the character '{character}', which is not Base58.");

      value = value * 58 + digit;
    }

    byte[] bytes = [.. new byte[text.TakeWhile(c => c == ALPHABET_BASE58[0]).Count()], .. value.ToByteArray(isUnsigned: true, isBigEndian: true)];

    if (bytes.Length != lengthPayload + LENGTH_CHECKSUM_BASE58
      || !ComputeHash256(bytes.AsSpan(0, lengthPayload)).AsSpan(0, LENGTH_CHECKSUM_BASE58).SequenceEqual(bytes.AsSpan(lengthPayload)))
      throw new FormatException($"{text} is not valid Base58Check of {lengthPayload} bytes.");

    return bytes[..lengthPayload];
  }

  public static byte[] Base58CheckToBinary(this string address)
  {
    return DecodeHash160(address, BYTE_LEADING_ADDRESS, "an address");
  }

  public static byte[] DecodeIDCustomToken(string iDCustomToken)
  {
    return DecodeHash160(iDCustomToken, BYTE_LEADING_ID_CUSTOM_TOKEN, "the ID of a custom token");
  }

  static byte[] DecodeHash160(string text, byte byteLeading, string description)
  {
    byte[] payload = DecodeBase58Check(text, 1 + LENGTH_HASH160);

    if (payload[0] != byteLeading)
      throw new FormatException($"{text} is not {description}.");

    return payload[1..];
  }

  public static (byte[] chainCode, byte[] keyPublic) DecodeKeyPublicExtended(string keyPublicExtended)
  {
    byte[] payload = DecodeBase58Check(keyPublicExtended, LENGTH_KEY_PUBLIC_EXTENDED);
    byte[] keyPublic = payload[45..];

    try
    {
      DOMAIN_SECP256K1.Curve.DecodePoint(keyPublic);
    }
    catch (ArgumentException)
    {
      throw new FormatException($"{keyPublicExtended} holds no compressed public key.");
    }

    return (payload[13..45], keyPublic);
  }

  static BigInteger ComputeIL(byte[] chainCode, byte[] keyPublic, uint index)
  {
    byte[] hash = HMACSHA512.HashData(chainCode, (byte[])[.. keyPublic, (byte)(index >> 24), (byte)(index >> 16), (byte)(index >> 8), (byte)index]);
    BigInteger iL = new(1, hash, 0, LENGTH_HASH256);

    return iL.CompareTo(DOMAIN_SECP256K1.N) < 0 ? iL : null;
  }

  public static byte[] DeriveKeyPublicChild(byte[] chainCode, byte[] keyPublic, uint index)
  {
    BigInteger iL = ComputeIL(chainCode, keyPublic, index);

    if (iL == null)
      return null;

    Org.BouncyCastle.Math.EC.ECPoint point = DOMAIN_SECP256K1.G.Multiply(iL).Add(DOMAIN_SECP256K1.Curve.DecodePoint(keyPublic)).Normalize();

    if (point.IsInfinity)
      return null;

    return point.GetEncoded(true);
  }

  public static string DeriveKeyPrivateChild(byte[] chainCode, string keyPrivate, uint index)
  {
    BigInteger iL = ComputeIL(chainCode, GetKeyPublic(keyPrivate), index);

    if (iL == null)
      return null;

    BigInteger keyPrivateChild = iL.Add(new BigInteger(keyPrivate)).Mod(DOMAIN_SECP256K1.N);

    return keyPrivateChild.SignValue == 0 ? null : keyPrivateChild.ToString();
  }
}
