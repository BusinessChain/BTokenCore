using System.Security.Cryptography;

namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected class SynchronizerAccounts
  {
    class SweepPartial
    {
      internal Header Header;
      internal byte[] Segment;
      internal int LengthSegment;
      internal int IndexEnd;
      internal HashSet<string> IPsPeers = new();
      internal bool IsSinglePeer;
      internal string IPPeerSingle;
      internal DateTime TimeRequestLast;
    }

    BlockchainBToken Blockchain;

    Header HeaderAccountsReplayed;

    (byte[] segment, Header header)[] SweepsDownload = new (byte[], Header)[COUNT_SEGMENTS];
    SweepPartial[] SweepsPartial = new SweepPartial[COUNT_SEGMENTS];
    Dictionary<byte[], (Header header, DateTime timeRequestLast)> HeadersSweepAwaited = new(new EqualityComparerByteArray());
    HashSet<string> IPsPeersProven = new();


    internal SynchronizerAccounts(BlockchainBToken blockchain)
    {
      Blockchain = blockchain;
    }

    internal void Load()
    {
      if (Blockchain.Accounts.Exists())
        if (Blockchain.ChainRoot.TryGetHeader(Blockchain.Accounts.GetHashBlockAppliedLast(), out Header headerAccounts))
          HeaderAccountsReplayed = headerAccounts;
        else
          Drop();
    }

    internal void Start()
    {
      if (!Blockchain.Accounts.Exists() && Blockchain.ChainRoot.HeaderRoot.Height == 0 && !Blockchain.IsBehindWindowStored())
        InstallAccounts(Blockchain.ChainRoot.HeaderRoot, []);

      ReplayAccounts();
    }

    internal void Drop()
    {
      Blockchain.Accounts.Drop();
      Blockchain.TXPool.Clear();
      HeaderAccountsReplayed = null;
    }

    internal void HandleTipUpdated()
    {
      ReplayAccounts();
      TryInstallSweeps();
    }

    internal void RollBack(Header header)
    {
      if (!Blockchain.Accounts.Exists() || HeaderAccountsReplayed != null && header.Height > HeaderAccountsReplayed.Height)
        return;

      if (header.Height <= Blockchain.Accounts.GetHeightInstalled())
      {
        HeaderAccountsReplayed ??= header;
        return;
      }

      Blockchain.Accounts.RollBack(header);

      if (HeaderAccountsReplayed != null)
        HeaderAccountsReplayed = header.HeaderPrevious;
    }

    internal bool IsAccountsAtTip()
    {
      return Blockchain.Accounts.Exists() && HeaderAccountsReplayed == null;
    }

    internal byte[] GetSegmentSweptByBlock(byte[] hashBlock)
    {
      if (!IsAccountsAtTip() || !Blockchain.ChainRoot.TryGetHeader(hashBlock, out Header header))
        return null;

      return Blockchain.Accounts.SerializeSegmentAtHeight(header.Height);
    }

    internal (Header header, int indexStart) FetchPartSweepMissingNext(string iPPeer, Func<Header, bool> canSupplierDeliver)
    {
      if (Blockchain.Accounts.Exists() || !IsWindowStoredForAccountsExchange())
        return (null, 0);

      Header header = FetchHeaderMissingNext(
        EnumerateHeadersSweepMissing(),
        HeadersSweepAwaited,
        h => canSupplierDeliver(h) && CanPeerFetchSweep(h, iPPeer));

      if (header == null)
        return (null, 0);

      int indexSegment = header.Height % COUNT_SEGMENTS;

      if (SweepsPartial[indexSegment]?.Header != header)
        SweepsPartial[indexSegment] = new SweepPartial { Header = header };

      SweepPartial sweep = SweepsPartial[indexSegment];

      if (sweep.IsSinglePeer && sweep.IPPeerSingle != iPPeer)
        sweep = SweepsPartial[indexSegment] = new SweepPartial { Header = header, IsSinglePeer = true, IPPeerSingle = iPPeer };

      sweep.TimeRequestLast = DateTime.UtcNow;

      return (header, sweep.IndexEnd);
    }

    bool CanPeerFetchSweep(Header header, string iPPeer)
    {
      SweepPartial sweep = SweepsPartial[header.Height % COUNT_SEGMENTS];

      if (sweep?.Header != header || !sweep.IsSinglePeer || sweep.IPPeerSingle == iPPeer)
        return true;

      TimeSpan timeIdle = DateTime.UtcNow - sweep.TimeRequestLast;

      return sweep.IPPeerSingle == null
        ? IPsPeersProven.Contains(iPPeer) || timeIdle >= TimeSpan.FromSeconds(SECONDS_DELAY_REQUEST_HEDGED)
        : timeIdle >= TimeSpan.FromSeconds(Network.TIMEOUT_REQUEST_SECONDS);
    }

    bool IsWindowStoredForAccountsExchange()
    {
      return Blockchain.GetHeightBlockStoredOldest() <= Blockchain.ChainRoot.HeaderTipBlockchain.Height - COUNT_MAX_BLOCKS_STORED + 1;
    }

    IEnumerable<Header> EnumerateHeadersSweepMissing()
    {
      Header header = Blockchain.ChainRoot.HeaderTipBlockchain.GetHeaderAncestor(Blockchain.ChainRoot.HeaderTipBlockchain.Height - BITCOIN_REORG_MARGIN);

      for (int i = 0; i < COUNT_SEGMENTS; i += 1, header = header.HeaderPrevious)
        if (SweepsDownload[header.Height % COUNT_SEGMENTS].header != header)
          yield return header;
    }

    internal bool TryAddPartSweep(byte[] hashBlock, int indexStart, int lengthSegment, byte[] buffer, int indexBuffer, int countBytes, string iPPeer)
    {
      if (Blockchain.Accounts.Exists()
        || !Blockchain.ChainRoot.TryGetHeader(hashBlock, out Header header)
        || header.Height > Blockchain.ChainRoot.HeaderTipBlockchain.Height)
        return true;

      int indexSegment = header.Height % COUNT_SEGMENTS;
      SweepPartial sweep = SweepsPartial[indexSegment];

      if (sweep?.Header != header || indexStart != sweep.IndexEnd || sweep.IsSinglePeer && sweep.IPPeerSingle != iPPeer)
        return true;

      HeadersSweepAwaited.Remove(hashBlock);

      sweep.IPsPeers.Add(iPPeer);

      if (indexStart == 0)
      {
        sweep.Segment = [];
        sweep.LengthSegment = lengthSegment;
      }

      if (lengthSegment == sweep.LengthSegment)
      {
        sweep.Segment = sweep.Segment.WriteGrowing(indexStart, buffer, indexBuffer, countBytes, lengthSegment);
        sweep.IndexEnd += countBytes;

        if (sweep.IndexEnd < lengthSegment)
          return true;

        if (SHA256.HashData(sweep.Segment).IsAllBytesEqual(((HeaderBToken)header).HashAccounts))
        {
          IPsPeersProven.UnionWith(sweep.IPsPeers);
          SweepsPartial[indexSegment] = null;

          if (!DatabaseAccounts.IsSegmentValid(sweep.Segment, indexSegment))
          {
            Blockchain.RejectBlock(header, new ProtocolException($"Segment {indexSegment} committed by block {header.Hash.ToHexString()} is invalid."));
            Blockchain.UpdateTipBlockchain(Blockchain.ChainRoot);
            return true;
          }

          SweepsDownload[indexSegment] = (sweep.Segment, header);

          TryInstallSweeps();
          return true;
        }
      }

      bool isPeerCulprit = sweep.IPsPeers.Count == 1;

      SweepsPartial[indexSegment] = new SweepPartial { Header = header, IsSinglePeer = !isPeerCulprit, TimeRequestLast = DateTime.UtcNow };

      return !isPeerCulprit;
    }

    void TryInstallSweeps()
    {
      if (Blockchain.Accounts.Exists() || !IsWindowStoredForAccountsExchange() || EnumerateHeadersSweepMissing().Any())
        return;

      Header headerTip = Blockchain.ChainRoot.HeaderTipBlockchain;

      InstallAccounts(headerTip.GetHeaderAncestor(headerTip.Height - BITCOIN_REORG_MARGIN), SweepsDownload);
    }

    void InstallAccounts(Header headerAccountsInstalled, IList<(byte[] segment, Header header)> sweeps)
    {
      Header headerFailed = null;

      try
      {
        Blockchain.LiteDatabase.RunTransaction(() => Blockchain.Accounts.Install(
          sweeps,
          headerAccountsInstalled,
          Blockchain.LoadBlockParsed,
          out headerFailed));
      }
      catch (ProtocolException exception) when (headerFailed != null)
      {
        Drop();
        Blockchain.RejectBlock(headerFailed, exception);
        Blockchain.UpdateTipBlockchain(Blockchain.ChainRoot);
        return;
      }
      catch
      {
        Drop();
        throw;
      }

      Array.Clear(SweepsDownload);
      Array.Clear(SweepsPartial);
      HeadersSweepAwaited.Clear();

      HeaderAccountsReplayed = headerAccountsInstalled;

      ReplayAccounts();
    }

    void ReplayAccounts()
    {
      if (HeaderAccountsReplayed == null)
        return;

      Header headerTip = Blockchain.ChainRoot.HeaderTipBlockchain;

      try
      {
        if (headerTip.GetHeaderAncestor(HeaderAccountsReplayed.Height) != HeaderAccountsReplayed)
          throw new ProtocolException($"A rollback reached the replayed block {HeaderAccountsReplayed.Hash.ToHexString()}.");

        while (HeaderAccountsReplayed != headerTip)
        {
          Header header = HeaderAccountsReplayed.HeaderNext;
          Block block = Blockchain.LoadBlockParsed(header);

          try
          {
            Blockchain.LiteDatabase.RunTransaction(() => Blockchain.Accounts.InsertBlock(block));
          }
          catch (ProtocolException exception)
          {
            Blockchain.RejectBlock(header, exception);
            break;
          }

          HeaderAccountsReplayed = header;
        }
      }
      catch (Exception exception)
      {
        Console.WriteLine($"Full check of the account database failed, the database is downloaded again: {exception.Message}");

        Drop();
        return;
      }

      HeaderAccountsReplayed = null;

      Blockchain.UpdateTipBlockchain(Blockchain.ChainRoot);
    }
  }
}
