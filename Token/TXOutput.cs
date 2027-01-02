namespace BTokenCore;

public partial class TXOutput
{
  internal byte[] Script;

  internal long Value;


  internal virtual void Serialize()
  { }
}
