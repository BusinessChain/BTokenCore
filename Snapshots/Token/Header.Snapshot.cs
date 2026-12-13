using System.Numerics;

namespace BTokenCore;

public abstract partial class Header
{
  internal virtual Dictionary<string, object> GetSnapshotState()
  {
    Dictionary<string, object> snapshotState = new()
    {
      ["hash"] = Hash.ToHexString(),
      ["version"] = Version,
      ["hashPrevious"] = HashPrevious.ToHexString(),
      ["merkleRoot"] = MerkleRoot.ToHexString(),
      ["nonce"] = Nonce,
      ["height"] = Height,
      ["anchors"] = Anchors.Select(a => a.GetSnapshotState()).ToList(),
      ["anchorsWinner"] = AnchorsWinner.Values.Select(a => a.GetSnapshotState()).ToList(),
      ["settlements"] = Settlements.Select(s => s.GetSnapshotState()).ToList()
    };

    if (HeaderParent != null)
    {
      snapshotState["heightParent"] = HeaderParent.Height;
      snapshotState["unixTimeSeconds"] = GetUnixTimeSeconds();
    }

    return snapshotState;
  }

  internal virtual uint GetUnixTimeSeconds()
  {
    return HeaderParent.GetUnixTimeSeconds();
  }
}
