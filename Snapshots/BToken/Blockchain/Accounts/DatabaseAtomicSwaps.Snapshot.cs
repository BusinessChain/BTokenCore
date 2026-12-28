namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class DatabaseAtomicSwaps
  {
    internal List<Dictionary<string, object>> GetSnapshotState(Func<AtomicSwap, bool> isSearched, HashSet<byte[]> iDsAccountOwn, HashSet<byte[]> iDsAtomicSwapOwn)
    {
      if (LoadAtomicSwaps() is not { } atomicSwaps)
        return null;

      int heightBitcoinTip = Blockchain.BlockchainParent.GetHeight();

      return atomicSwaps.Where(s => isSearched(s.atomicSwap)
        || iDsAtomicSwapOwn.Contains(s.atomicSwap.ID)
        || iDsAccountOwn.Contains(s.atomicSwap.IDAccountRefund)
        || iDsAccountOwn.Contains(s.reservation?.iDAccountReceive)
        || iDsAccountOwn.Contains(s.payment?.iDAccountReceive)).Select(s =>
      {
        bool isDeleted = s.atomicSwap.HeightDeleted > 0;

        Dictionary<string, object> atomicSwap = new()
        {
          ["iDAtomicSwap"] = s.atomicSwap.ID.ToHexString(),
          ["value"] = s.atomicSwap.Value,
          ["amountBitcoin"] = s.atomicSwap.AmountBitcoin,
          ["address"] = s.atomicSwap.IDAccountRefund.BinaryToBase58Check(),
          ["countBlocksReservationExpires"] = TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES,
          ["heightCreated"] = s.atomicSwap.HeightCreated,
          ["isOpen"] = !isDeleted && s.reservation == null && s.payment == null && heightBitcoinTip < s.atomicSwap.HeightBitcoinOpenLast,
          ["isPaid"] = s.payment != null,
          ["isReleased"] = !isDeleted && s.isFinished && s.payment != null,
          ["isRefunded"] = !isDeleted && s.isFinished && s.payment == null,
          ["isDeleted"] = isDeleted
        };

        if (s.atomicSwap.IDCustomToken != null)
          atomicSwap["iDCustomToken"] = s.atomicSwap.IDCustomToken.EncodeIDCustomToken();

        if (s.payment == null && !s.isFinished)
          atomicSwap["heightBitcoinOpenLast"] = s.atomicSwap.HeightBitcoinOpenLast;

        if (!s.isFinished && s.heightBitcoinEnd <= heightBitcoinTip)
          atomicSwap["heightCredit"] = GetHeightCredit(s.heightBitcoinEnd);

        if (s.reservation is (byte[] iDAccountReceive, int heightBitcoinReservation, int depthReservation, int heightBitcoinDeadline))
        {
          atomicSwap["addressReceive"] = iDAccountReceive.BinaryToBase58Check();
          atomicSwap["heightBitcoinReservation"] = heightBitcoinReservation;
          atomicSwap["depthReservation"] = depthReservation;
          atomicSwap["heightBitcoinDeadline"] = heightBitcoinDeadline;
        }

        if (s.payment is (byte[] iDAccountReceivePaid, int heightBitcoinPayment))
        {
          atomicSwap["addressReceive"] = iDAccountReceivePaid.BinaryToBase58Check();
          atomicSwap["heightBitcoinPayment"] = heightBitcoinPayment;
        }

        return atomicSwap;
      }).ToList();
    }

    int GetHeightCredit(int heightBitcoin)
    {
      for (Header header = Blockchain.ChainRoot.HeaderTipBlockchain; header != null; header = header.HeaderNext)
        if (header.HeaderParent == null || header.HeaderParent.Height >= heightBitcoin)
          return header.Height;

      return Blockchain.GetHeightHeaderTip() + 1;
    }
  }
}
