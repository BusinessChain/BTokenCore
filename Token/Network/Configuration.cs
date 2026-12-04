namespace BTokenCore;


internal partial class Network
{
  internal class Configuration
  {
    internal const ulong NODE_NETWORK = 1;

    internal int Port;
    internal byte[] MagicBytes;
    internal UInt32 ProtocolVersion;
    internal ulong NetworkServicesLocal = 0;
    internal ulong NetworkServicesRemote = 0;
    internal string UserAgent = "/BTokenCore:0.0.0/";
    internal string[] SeedAddresses = [];
    internal int CountMaxOutboundConnections = 8;
    internal int CountMaxInboundConnections = 0;
    internal bool EnableRelay;
    internal bool IsClient;
  }
}