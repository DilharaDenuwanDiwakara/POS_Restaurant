using System.Data;

namespace PointOfSale.Core.Interfaces.Services
{
    /// <summary>
    /// Single Crystal Reports print path for cash-style vouchers (Cash In-Out and Guide Commission).
    /// Blocking: call from a background thread. Throws <see cref="System.InvalidOperationException"/>
    /// when no printer is configured or there is nothing to print.
    /// </summary>
    public interface ICashVoucherPrintService
    {
        /// <summary>Cash In-Out receipt (CashTransactionReceipt.rpt).</summary>
        void Print(DataTable voucherData);

        /// <summary>Guide commission voucher (GuideCommissionVoucher.rpt).</summary>
        void PrintGuideCommissionVoucher(DataTable voucherData);
    }
}
