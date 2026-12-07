namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class ItemPartial
  {
    internal Header Header;
    byte[] Buffer = [];
    int Length;
    int IndexEnd;
    List<(string iPPeer, int length, int indexStart, int indexEnd)> Parts = new();
    byte[] BufferBad;
    int LengthBad;
    List<(string iPPeer, int length, int indexStart, int indexEnd)> PartsBad = new();
    bool IsSinglePeer;
    string IPPeerSingle;
    DateTime TimeRequestLast;
    internal bool IsAwaited;
    internal DateTime TimeAwaited;
    bool IsJudging;


    internal bool CanPeerFetch(string iPPeer, bool isPeerPreferred)
    {
      if (IsJudging)
        return false;

      if (!IsSinglePeer || IPPeerSingle == iPPeer)
        return true;

      TimeSpan timeIdle = DateTime.UtcNow - TimeRequestLast;

      return IPPeerSingle == null
        ? isPeerPreferred || timeIdle >= TimeSpan.FromSeconds(Blockchain.SECONDS_DELAY_REQUEST_HEDGED)
        : timeIdle >= TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS);
    }

    internal bool IsHedgeDue()
    {
      return DateTime.UtcNow - TimeAwaited >= TimeSpan.FromSeconds(Blockchain.SECONDS_DELAY_REQUEST_HEDGED);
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
      if (IsJudging || indexStart != IndexEnd || IsSinglePeer && IPPeerSingle != iPPeer)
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

    internal List<(string iPPeer, int length)> GetParts()
    {
      return Parts.Select(p => (p.iPPeer, p.indexEnd - p.indexStart)).ToList();
    }

    internal IEnumerable<string> GetIPsPeers()
    {
      return Parts.Select(p => p.iPPeer).Distinct();
    }

    internal bool TryStartJudging(out byte[] buffer)
    {
      buffer = Buffer;

      if (Parts[^1].length != Length)
        return false;

      IsJudging = true;
      return true;
    }

    internal List<string> Finish(bool isItemValid)
    {
      IsJudging = false;

      if (isItemValid)
        return PartsBad
          .Where(p => p.length != Length
            || p.length == LengthBad && !BufferBad.AsSpan(p.indexStart, p.indexEnd - p.indexStart).SequenceEqual(Buffer.AsSpan(p.indexStart, p.indexEnd - p.indexStart)))
          .Select(p => p.iPPeer)
          .Distinct()
          .ToList();

      List<string> iPsCulprit = GetIPsPeers().ToList();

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

      return iPsCulprit;
    }
  }
}
