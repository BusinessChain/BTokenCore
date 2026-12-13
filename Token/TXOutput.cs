namespace BTokenCore;

public class TXOutput
{
  internal byte[] Script;

  internal long Value;


  internal virtual Dictionary<string, object> GetSnapshotState()
  {
    return new Dictionary<string, object>();
  }
}
