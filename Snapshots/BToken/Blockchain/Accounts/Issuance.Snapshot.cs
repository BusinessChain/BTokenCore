using System.Text;


namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class Issuance
  {
    internal void AddSnapshotState(Dictionary<string, object> snapshotState)
    {
      snapshotState["name"] = GetName();
      snapshotState["hashContract"] = Convert.ToHexString(HashContract);
      snapshotState["isTransferOnlyToIssuer"] = IsTransferOnlyToIssuer;

      for (int i = 0; i < Fields.Count; i += 1)
        snapshotState[NAMES_FIELD[i]] = Encoding.UTF8.GetString(Fields[i]);
    }
  }
}
