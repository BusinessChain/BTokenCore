namespace BTokenCore;


public partial class TXOutputTokenAnchor : TXOutput
{
  internal override Dictionary<string, object> GetSnapshotState()
  {
    Dictionary<string, object> snapshotState = base.GetSnapshotState();

    snapshotState["iDToken"] = IDToken.ToHexString();
    snapshotState["hashBlockReferenced"] = HashBlockReferenced.ToHexString();
    snapshotState["hashBlockPreviousReferenced"] = HashBlockPreviousReferenced.ToHexString();

    return snapshotState;
  }
}
