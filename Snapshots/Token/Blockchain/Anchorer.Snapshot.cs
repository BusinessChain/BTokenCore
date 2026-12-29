using LiteDB;


namespace BTokenCore;

internal abstract partial class Blockchain
{
  internal abstract partial class Anchorer
  {
    internal virtual Dictionary<string, object> GetSnapshotState(HashSet<byte[]> iDsAccount)
    {
      return new Dictionary<string, object>
      {
        ["anchors"] = TXsStored.FindAll().Select(documentAnchor =>
        {
          TX anchor = ParseTXStored(documentAnchor);
          int heightConfirmed = documentAnchor[NAME_FIELD_HEIGHT_CONFIRMED].AsInt32;

          Dictionary<string, object> snapshotAnchor = anchor.GetSnapshotState();
          snapshotAnchor["heightConfirmed"] = heightConfirmed;
          snapshotAnchor["isSent"] = !IsAnchorQueued(anchor);
          snapshotAnchor["isMissed"] = heightConfirmed == 0 ? IsAnchorMissed(anchor) : heightConfirmed != anchor.LockTime + 1;

          return snapshotAnchor;
        }).ToList()
      };
    }
  }
}
