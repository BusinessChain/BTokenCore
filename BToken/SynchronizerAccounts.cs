using System.Security.Cryptography;

namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  protected class SynchronizerAccounts
  {
    BlockchainBToken Blockchain;

    Header HeaderAccountsReplayed;

    (byte[] segment, Header header)[] SweepsDownload = new (byte[], Header)[COUNT_SEGMENTS];
    ItemPartial[] SweepsPartial = new ItemPartial[COUNT_SEGMENTS];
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
        SweepsPartial[indexSegment] = new ItemPartial { Header = header };

      return (header, SweepsPartial[indexSegment].Fetch(iPPeer));
    }

    bool CanPeerFetchSweep(Header header, string iPPeer)
    {
      ItemPartial sweep = SweepsPartial[header.Height % COUNT_SEGMENTS];

      return sweep?.Header != header || sweep.CanPeerFetch(iPPeer, IPsPeersProven.Contains(iPPeer));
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

    internal List<string> TryAddPartSweep(byte[] hashBlock, int indexStart, int lengthSegment, byte[] buffer, int indexBuffer, int countBytes, string iPPeer)
    {
      if (Blockchain.Accounts.Exists()
        || !Blockchain.ChainRoot.TryGetHeader(hashBlock, out Header header)
        || header.Height > Blockchain.ChainRoot.HeaderTipBlockchain.Height)
        return [];

      int indexSegment = header.Height % COUNT_SEGMENTS;
      ItemPartial sweep = SweepsPartial[indexSegment];

      if (sweep?.Header != header || !sweep.TryAddPart(indexStart, lengthSegment, buffer, indexBuffer, countBytes, iPPeer))
        return [];

      HeadersSweepAwaited.Remove(hashBlock);

      if (!sweep.IsComplete())
        return [];

      if (!sweep.TryFinish(segment => SHA256.HashData(segment).IsAllBytesEqual(((HeaderBToken)header).HashAccounts), out List<string> iPsCulprit))
        return iPsCulprit;

      IPsPeersProven.UnionWith(sweep.GetIPsPeers());
      SweepsPartial[indexSegment] = null;

      if (!DatabaseAccounts.IsSegmentValid(sweep.Buffer, indexSegment))
      {
        Blockchain.RejectBlock(header, new ProtocolException($"Segment {indexSegment} committed by block {header.Hash.ToHexString()} is invalid."));
        Blockchain.UpdateTipBlockchain(Blockchain.ChainRoot);
        return iPsCulprit;
      }

      SweepsDownload[indexSegment] = (sweep.Buffer, header);

      TryInstallSweeps();
      return iPsCulprit;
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
