namespace BTokenCore;

public partial class TXOutput
{
  internal virtual Dictionary<string, object> GetSnapshotState()
  {
    return new Dictionary<string, object>();
  }
}
