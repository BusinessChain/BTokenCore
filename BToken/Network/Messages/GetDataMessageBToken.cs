namespace BTokenCore;

internal partial class NetworkBToken : Network
{
  class GetDataMessageBToken : GetDataMessage
  {
    protected override async Task ServeBlock(Peer peer, Inventory inventory)
    { }
  }
}
