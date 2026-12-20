namespace BTokenCore;

internal partial class BlockchainBToken : Blockchain
{
  internal partial class DatabaseAtomicSwaps
  {
    internal List<Dictionary<string, object>> GetSnapshotState()
    {
      if (LoadAtomicSwaps() is not { } atomicSwaps)
        return null;

      int heightTip = Blockchain.GetHeight();
      int heightBitcoinTip = Blockchain.BlockchainParent.GetHeight();

      return atomicSwaps.Select(s =>
      {
        bool isDeleted = s.atomicSwap.HeightDeleted > 0;
        int heightCreditRefund = s.atomicSwap.HeightCreated + TXOutputAtomicSwap.COUNT_BLOCKS_REFUND;

        Dictionary<string, object> atomicSwap = new()
        {
          ["iDAtomicSwap"] = s.atomicSwap.ID.ToHexString(),
          ["value"] = s.atomicSwap.Value,
          ["amountBitcoin"] = s.atomicSwap.AmountBitcoin,
          ["address"] = s.atomicSwap.IDAccountRefund.BinaryToBase58Check(),
          ["countBlocksReservationExpires"] = s.atomicSwap.CountBlocksReservationExpires,
          ["heightCreated"] = s.atomicSwap.HeightCreated,
          ["isOpen"] = !isDeleted && s.reservation == null && s.payment == null && heightTip + 2 < heightCreditRefund,
          ["isPaid"] = s.payment != null,
          ["isReleased"] = !isDeleted && s.isFinished && s.payment != null,
          ["isRefunded"] = !isDeleted && s.isFinished && s.payment == null,
          ["isDeleted"] = isDeleted
        };

        if (s.atomicSwap.IDCustomToken != null)
          atomicSwap["iDCustomToken"] = s.atomicSwap.IDCustomToken.EncodeIDCustomToken();

        if (s.payment == null && !s.isFinished)
          atomicSwap["heightRefund"] = Math.Max(heightCreditRefund - 1, heightTip + (s.reservation?.heightBitcoinDeadline - heightBitcoinTip ?? 1));

        if (s.reservation is (byte[] iDAccountReceive, int heightBitcoinDeadline))
        {
          atomicSwap["addressReceive"] = iDAccountReceive.BinaryToBase58Check();
          atomicSwap["heightBitcoinReservation"] = heightBitcoinDeadline - s.atomicSwap.CountBlocksReservationExpires;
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
