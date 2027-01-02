using System.Numerics;

namespace BTokenCore;

internal partial class BlockchainBitcoin : Blockchain
{
  internal partial class HeaderBitcoin : Header
  {
    internal const int COUNT_HEADER_BYTES = 80;

    internal uint NBits;

    internal uint UnixTimeSeconds;

    const int RETARGETING_BLOCK_INTERVAL = 2016;
    const ulong RETARGETING_TIMESPAN_INTERVAL_SECONDS = 14 * 24 * 60 * 60;

    static readonly BigInteger DIFFICULTY_1_TARGET = ParseTarget(0x1D00FFFF);


    internal HeaderBitcoin(
      byte[] headerHash,
      uint version,
      byte[] hashPrevious,
      byte[] merkleRootHash,
      uint unixTimeSeconds,
      uint nBits,
      uint nonce)
    {
      Hash = headerHash;
      Version = version;
      HashPrevious = hashPrevious;
      MerkleRoot = merkleRootHash;
      UnixTimeSeconds = unixTimeSeconds;
      NBits = nBits;
      Nonce = nonce;
    }

    internal HeaderBitcoin(byte[] buffer, ref int index)
      : base(buffer, ref index, COUNT_HEADER_BYTES)
    {
      UnixTimeSeconds = buffer.Read<uint>(ref index);

      bool isBlockTimePremature = UnixTimeSeconds >
        (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 2 * 60 * 60);

      if (isBlockTimePremature)
        throw new ProtocolException($"Timestamp premature {DateTimeOffset.FromUnixTimeSeconds(UnixTimeSeconds)}.");

      NBits = buffer.Read<uint>(ref index);

      if (new BigInteger(Hash, isUnsigned: true) > ParseTarget(NBits))
        throw new ProtocolException($"Header hash {Hash.ToHexString()} greater than NBits {NBits}.");

      Nonce = buffer.Read<uint>(ref index);
    }

    internal override void AppendToHeader(Header headerPrevious)
    {
      uint medianTimePastSeconds = GetMedianTimePastSeconds(headerPrevious as HeaderBitcoin);

      if (UnixTimeSeconds < medianTimePastSeconds)
        throw new ProtocolException(
          $"Header {this} with unix time {DateTimeOffset.FromUnixTimeSeconds(UnixTimeSeconds)} " +
          $"is older than median time past {DateTimeOffset.FromUnixTimeSeconds(medianTimePastSeconds)}.");

      uint targetBitsNew = GetNextTarget((HeaderBitcoin)headerPrevious);

      if (NBits != targetBitsNew)
        throw new ProtocolException(
          $"nBits {NBits} not equal to target nBits {targetBitsNew} in header {this}.");

      base.AppendToHeader(headerPrevious);
    }

    protected override BigInteger GetWork()
    {
      return (BigInteger.One << 256) / (ParseTarget(NBits) + 1);
    }

    static BigInteger ParseTarget(uint nBits)
    {
      int exponent = (int)(nBits >> 24) & 0x7F;

      return (BigInteger)(nBits & 0x00FFFFFF) << 8 * (exponent - 3);
    }

    static uint GetMedianTimePastSeconds(HeaderBitcoin header)
    {
      const int MEDIAN_TIME_PAST = 11;

      List<uint> timestampsPast = new();

      int depth = 0;
      while (depth < MEDIAN_TIME_PAST)
      {
        timestampsPast.Add(header.UnixTimeSeconds);

        if (header.HeaderPrevious == null)
          break;

        header = header.HeaderPrevious as HeaderBitcoin;
        depth++;
      }

      timestampsPast.Sort();

      return timestampsPast[timestampsPast.Count / 2];
    }

    static uint GetNextTarget(HeaderBitcoin header)
    {
      if (((header.Height + 1) % RETARGETING_BLOCK_INTERVAL) != 0)
        return header.NBits;

      HeaderBitcoin headerIntervalStart = header;
      int depth = RETARGETING_BLOCK_INTERVAL;

      while (--depth > 0 && headerIntervalStart.HeaderPrevious != null)
        headerIntervalStart = headerIntervalStart.HeaderPrevious as HeaderBitcoin;

      ulong actualTimespan = (ulong)Math.Clamp(
        (long)header.UnixTimeSeconds - headerIntervalStart.UnixTimeSeconds,
        (long)RETARGETING_TIMESPAN_INTERVAL_SECONDS / 4,
        (long)RETARGETING_TIMESPAN_INTERVAL_SECONDS * 4);

      BigInteger targetNew = BigInteger.Min(
        DIFFICULTY_1_TARGET,
        ParseTarget(header.NBits) * actualTimespan / RETARGETING_TIMESPAN_INTERVAL_SECONDS);

      int exponent = targetNew.GetByteCount();

      return (uint)exponent << 24 | (uint)(targetNew >> 8 * (exponent - 3));
    }

    internal override byte[] Serialize()
    {
      byte[] buffer = SerializePrefix(COUNT_HEADER_BYTES);

      BitConverter.GetBytes(UnixTimeSeconds).CopyTo(buffer, 68);

      BitConverter.GetBytes(NBits).CopyTo(buffer, 72);

      BitConverter.GetBytes(Nonce).CopyTo(buffer, 76);

      return buffer;
    }
  }
}
