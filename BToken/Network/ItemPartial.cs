namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class ItemPartial
  {
    internal Header Header;
    byte[] Buffer = [];
    int Length;
    int IndexEnd;
    List<(PeerBToken peer, int length, int indexStart, int indexEnd)> Parts = new();
    byte[] BufferBad;
    int LengthBad;
    List<(PeerBToken peer, int length, int indexStart, int indexEnd)> PartsBad = new();
    bool IsSinglePeer;
    PeerBToken PeerSingle;
    DateTime TimeRequestLast;
    internal bool IsAwaited;
    internal DateTime TimeAwaited;
    bool IsJudging;


    internal bool CanPeerFetch(PeerBToken peer, bool isPeerPreferred)
    {
      if (IsJudging)
        return false;

      if (!IsSinglePeer || PeerSingle == peer)
        return true;

      TimeSpan timeIdle = DateTime.UtcNow - TimeRequestLast;

      return PeerSingle == null
        ? isPeerPreferred || timeIdle >= TimeSpan.FromSeconds(Blockchain.SECONDS_DELAY_REQUEST_HEDGED)
        : timeIdle >= TimeSpan.FromSeconds(TIMEOUT_REQUEST_SECONDS);
    }

    internal bool IsHedgeDue()
    {
      return DateTime.UtcNow - TimeAwaited >= TimeSpan.FromSeconds(Blockchain.SECONDS_DELAY_REQUEST_HEDGED);
    }

    internal int Fetch(PeerBToken peer)
    {
      if (IsSinglePeer && PeerSingle != peer)
      {
        PeerSingle = peer;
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

    internal bool TryAddPart(int indexStart, int length, byte[] buffer, int indexBuffer, int countBytes, PeerBToken peer)
    {
      if (IsJudging || indexStart != IndexEnd || IsSinglePeer && PeerSingle != peer)
        return false;

      if (indexStart == 0)
        Length = length;

      Parts.Add((peer, length, indexStart, indexStart + countBytes));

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
      return Parts.Select(p => (p.peer.GetIP(), p.indexEnd - p.indexStart)).ToList();
    }

    internal IEnumerable<PeerBToken> GetPeers()
    {
      return Parts.Select(p => p.peer).Distinct();
    }

    internal bool TryStartJudging(out byte[] buffer)
    {
      buffer = Buffer;

      if (Parts[^1].length != Length)
        return false;

      IsJudging = true;
      return true;
    }

    internal List<PeerBToken> Finish(bool isItemValid)
    {
      IsJudging = false;

      if (isItemValid)
        return PartsBad
          .Where(p => p.length != Length
            || p.length == LengthBad && !BufferBad.AsSpan(p.indexStart, p.indexEnd - p.indexStart).SequenceEqual(Buffer.AsSpan(p.indexStart, p.indexEnd - p.indexStart)))
          .Select(p => p.peer)
          .Distinct()
          .ToList();

      List<PeerBToken> peersCulprit = GetPeers().ToList();

      if (peersCulprit.Count > 1)
      {
        peersCulprit.Clear();

        IsSinglePeer = true;
        BufferBad = Buffer;
        LengthBad = Length;
        PartsBad = Parts;
      }

      PeerSingle = null;
      TimeRequestLast = DateTime.UtcNow;
      Restart();

      return peersCulprit;
    }
  }
}
