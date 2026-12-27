namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class DatabaseAtomicSwaps
  {
    internal List<Dictionary<string, object>> GetSnapshotState(Func<AtomicSwap, bool> isSearched, HashSet<byte[]> iDsAccountOwn, HashSet<byte[]> iDsAtomicSwapOwn)
    {
      if (LoadAtomicSwaps() is not { } atomicSwaps)
        return null;

      int heightTip = Blockchain.GetHeight();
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
          ["isOpen"] = !isDeleted && s.reservation == null && s.payment == null && heightTip + 2 < s.atomicSwap.HeightRefund,
          ["isPaid"] = s.payment != null,
          ["isReleased"] = !isDeleted && s.isFinished && s.payment != null,
          ["isRefunded"] = !isDeleted && s.isFinished && s.payment == null,
          ["isDeleted"] = isDeleted
        };

        if (s.atomicSwap.IDCustomToken != null)
          atomicSwap["iDCustomToken"] = s.atomicSwap.IDCustomToken.EncodeIDCustomToken();

        if (s.payment == null && !s.isFinished)
          atomicSwap["heightRefund"] = Math.Max(s.atomicSwap.HeightRefund - 1, heightTip + (s.reservation?.heightBitcoinDeadline - heightBitcoinTip ?? 1));

        if (s.reservation is (byte[] iDAccountReceive, int heightBitcoinDeadline))
        {
          atomicSwap["addressReceive"] = iDAccountReceive.BinaryToBase58Check();
          atomicSwap["heightBitcoinReservation"] = heightBitcoinDeadline - TXOutputAtomicSwap.COUNT_BLOCKS_RESERVATION_EXPIRES;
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
  }
}
