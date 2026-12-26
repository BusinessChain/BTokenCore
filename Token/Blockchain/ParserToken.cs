using System.Security.Cryptography;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal abstract class ParserToken
  {
    const int COUNT_ANCHORS_MAX = 16;

    internal abstract Header ParseHeader(byte[] buffer, ref int index);

    internal abstract TX ParseTX(byte[] buffer, ref int index, bool isCoinbase, bool verifySignatures);

    internal int ParseBlockHeader(Block block)
    {
      int startIndex = 0;

      Header header = ParseHeader(block.Buffer, ref startIndex);

      if (!block.Header.Hash.IsAllBytesEqual(header.Hash) || !block.Header.HashPrevious.IsAllBytesEqual(header.HashPrevious))
        throw new ProtocolException($"Received unexpected block {header} expected was {block.Header}.");

      header.CopyTo(block.Header);

      return startIndex;
    }

    internal virtual void ParseBlock(Block block, bool verifySignatures)
    {
      int startIndex;

      try
      {
        startIndex = ParseBlockHeader(block);

        int countTXs = VarInt.GetInt(block.Buffer, ref startIndex);

        if (countTXs == 0)
          throw new ProtocolException($"Block {block} lacks coinbase transaction.");

        HashSet<byte[]> hashesTX = new(new EqualityComparerByteArray());

        for (int t = 0; t < countTXs; t += 1)
        {
          TX tX = ParseTX(block.Buffer, ref startIndex, isCoinbase: t == 0, verifySignatures);

          if (!hashesTX.Add(tX.Hash))
            throw new ProtocolException($"Block {block.Header.Hash.ToHexString()} contains transaction {tX.Hash.ToHexString()} twice.");

          block.TXs.Add(tX);
        }
      }
      catch (Exception exception) when (exception is ArgumentException or IndexOutOfRangeException)
      {
        throw new ProtocolException($"Block {block.Header.Hash.ToHexString()} is truncated or malformed.", exception);
      }

      block.LengthDataPayload = startIndex;

      if (!block.Header.MerkleRoot.IsAllBytesEqual(block.ComputeMerkleRoot()))
        throw new ProtocolException("Header merkle root not equal to computed transactions merkle root.");
    }

    internal static byte[] SerializeAnchors(IEnumerable<TXOutputTokenAnchor> anchors)
    {
      List<TXOutputTokenAnchor> anchorsSerialized = anchors.ToList();
      List<byte> bytes = [.. VarInt.GetBytes(anchorsSerialized.Count)];

      foreach (TXOutputTokenAnchor anchor in anchorsSerialized)
      {
        anchor.Serialize();
        bytes.AddRange(anchor.Script);
      }

      return bytes.ToArray();
    }

    internal static List<TXOutputTokenAnchor> ParseAnchors(byte[] buffer, ref int index)
    {
      int countAnchors = VarInt.GetInt(buffer, ref index);
      List<TXOutputTokenAnchor> anchors = new();

      for (int i = 0; i < countAnchors; i++)
        anchors.Add(new(buffer, ref index));

      return anchors;
    }

    internal static IEnumerable<TXOutputTokenAnchor> EnumerateAnchorsEligible(List<TX> tXs, int height)
    {
      return tXs.Where(t => t.LockTime == height - 1).SelectMany(t => t.TXOutputs.OfType<TXOutputTokenAnchor>());
    }

    internal static byte[] SerializeSettlements(List<TXOutputSettlement> settlements)
    {
      List<byte> bytes = [.. VarInt.GetBytes(settlements.Count)];

      foreach (TXOutputSettlement settlement in settlements)
      {
        settlement.Serialize();
        bytes.AddRange(settlement.Script);

        if (!settlement.IsPayment)
        {
          bytes.AddRange(settlement.IDAccountReceive);
          continue;
        }

        bytes.AddRange(VarInt.GetBytes(settlement.OutputsPaid.Count));

        foreach (TXOutputP2PKH outputPaid in settlement.OutputsPaid)
        {
          bytes.AddRange(BitConverter.GetBytes(outputPaid.Value));
          bytes.AddRange(outputPaid.IDAccount);
        }
      }

      return bytes.ToArray();
    }

    internal static List<TXOutputSettlement> ParseSettlements(byte[] buffer, ref int index)
    {
      int countSettlements = VarInt.GetInt(buffer, ref index);
      List<TXOutputSettlement> settlements = new();

      for (int i = 0; i < countSettlements; i++)
      {
        TXOutputSettlement settlement = new(buffer, ref index);

        if (settlement.IsPayment)
        {
          int countOutputsPaid = VarInt.GetInt(buffer, ref index);

          for (int j = 0; j < countOutputsPaid; j++)
          {
            long value = buffer.Read<long>(ref index);
            settlement.OutputsPaid.Add(new(value, buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160)));
          }
        }
        else
          settlement.IDAccountReceive = buffer.ReadBytes(ref index, Crypto.LENGTH_HASH160);

        settlements.Add(settlement);
      }

      return settlements;
    }

    internal static List<TXOutputSettlement> EnumerateSettlements(List<TX> tXs)
    {
      List<TXOutputSettlement> settlements = new();

      foreach (TX tX in tXs)
      {
        bool isPaymentFound = false;

        foreach (TXOutputSettlement settlement in tX.TXOutputs.OfType<TXOutputSettlement>())
        {
          if (settlement.IsPayment)
          {
            if (isPaymentFound)
              continue;

            isPaymentFound = true;
            settlement.OutputsPaid = tX.TXOutputs.OfType<TXOutputP2PKH>().ToList();
          }
          else if (settlement.IDAccountReceive == null)
            continue;

          settlements.Add(settlement);
        }
      }

      return settlements;
    }

    internal static byte[] ComputeHashAnchors(IEnumerable<TXOutputTokenAnchor> anchors)
    {
      return SHA256.HashData(anchors.SelectMany(a => a.IDToken.Concat(a.HashBlockReferenced).Concat(a.HashBlockPreviousReferenced)).ToArray());
    }

    internal static void DrawAnchorsWinner(Header header, List<TXOutputTokenAnchor> anchors, int countLevelsBelowRoot)
    {
      Dictionary<byte[], byte[]> scoresAnchorWinner = new(new EqualityComparerByteArray());

      Header headerRoot = header;

      for (int level = 0; level < countLevelsBelowRoot && headerRoot != null; level++)
        headerRoot = headerRoot.HeaderParent;

      if (headerRoot != null)
        foreach (TXOutputTokenAnchor tokenAnchor in anchors)
        {
          byte[] scoreAnchor = SHA256.HashData([.. headerRoot.Hash, .. tokenAnchor.HashBlockReferenced, .. tokenAnchor.HashBlockPreviousReferenced]);

          if (!scoresAnchorWinner.TryGetValue(tokenAnchor.IDToken, out byte[] scoreAnchorWinner)
            || scoreAnchor.IsLessThan(scoreAnchorWinner))
          {
            scoresAnchorWinner[tokenAnchor.IDToken] = scoreAnchor;
            header.AnchorsWinner[tokenAnchor.IDToken] = tokenAnchor;
          }
        }

      header.Anchors = header.AnchorsWinner.Values.Concat(anchors.Except(header.AnchorsWinner.Values)).Take(COUNT_ANCHORS_MAX).ToList();
    }
  }
}
