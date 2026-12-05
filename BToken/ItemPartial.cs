namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  class ItemPartial
  {
    internal Header Header;
    internal byte[] Buffer = [];
    int Length;
    int IndexEnd;
    List<(string iPPeer, int length, int indexStart, int indexEnd)> Parts = new();
    byte[] BufferBad;
    int LengthBad;
    List<(string iPPeer, int length, int indexStart, int indexEnd)> PartsBad = new();
    bool IsSinglePeer;
    string IPPeerSingle;
    DateTime TimeRequestLast;


    internal bool CanPeerFetch(string iPPeer, bool isPeerPreferred)
    {
      if (!IsSinglePeer || IPPeerSingle == iPPeer)
        return true;

      TimeSpan timeIdle = DateTime.UtcNow - TimeRequestLast;

      return IPPeerSingle == null
        ? isPeerPreferred || timeIdle >= TimeSpan.FromSeconds(SECONDS_DELAY_REQUEST_HEDGED)
        : timeIdle >= TimeSpan.FromSeconds(Network.TIMEOUT_REQUEST_SECONDS);
    }

    internal int Fetch(string iPPeer)
    {
      if (IsSinglePeer && IPPeerSingle != iPPeer)
      {
        IPPeerSingle = iPPeer;
        Restart();
      }

      TimeRequestLast = DateTime.UtcNow;

      return IndexEnd;
    }

    void Restart()
    {
      Buffer = [];
      IndexEnd = 0;
      Parts = new();
    }

    internal bool TryAddPart(int indexStart, int length, byte[] buffer, int indexBuffer, int countBytes, string iPPeer)
    {
      if (indexStart != IndexEnd || IsSinglePeer && IPPeerSingle != iPPeer)
        return false;

      if (indexStart == 0)
        Length = length;

      Parts.Add((iPPeer, length, indexStart, indexStart + countBytes));

      if (length == Length)
      {
        Buffer = Buffer.WriteGrowing(indexStart, buffer, indexBuffer, countBytes, Length);
        IndexEnd += countBytes;
      }

      return true;
    }

    internal bool IsComplete()
    {
      return IndexEnd == Length || Parts[^1].length != Length;
    }

    internal IEnumerable<string> GetIPsPeers()
    {
      return Parts.Select(p => p.iPPeer).Distinct();
    }

    internal bool TryFinish(Func<byte[], bool> isItemValid, out List<string> iPsCulprit)
    {
      if (Parts[^1].length == Length && isItemValid(Buffer))
      {
        iPsCulprit = PartsBad
          .Where(p => p.length != Length
            || p.length == LengthBad && !BufferBad.AsSpan(p.indexStart, p.indexEnd - p.indexStart).SequenceEqual(Buffer.AsSpan(p.indexStart, p.indexEnd - p.indexStart)))
          .Select(p => p.iPPeer)
          .Distinct()
          .ToList();

        return true;
      }

      iPsCulprit = GetIPsPeers().ToList();

      if (iPsCulprit.Count > 1)
      {
        iPsCulprit.Clear();

        IsSinglePeer = true;
        BufferBad = Buffer;
        LengthBad = Length;
        PartsBad = Parts;
      }

      IPPeerSingle = null;
      TimeRequestLast = DateTime.UtcNow;
      Restart();

      return false;
    }
  }
}
