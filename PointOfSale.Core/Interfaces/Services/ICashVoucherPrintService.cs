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
        void Print(DataTable voucherData);
    }
}
