using System;
using System.Data;
using CrystalDecisions.CrystalReports.Engine;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.UI.Reports;

namespace PointOfSale.UI.Services
{
    /// <summary>
    /// The one Crystal Reports print path for cash-style vouchers: Cash In-Out receipts and
    /// Guide Commission vouchers both feed a DataTable through here (CashTransactionReceipt layout).
    /// To switch Guide vouchers to a dedicated .rpt later, change the report class in this one method.
    /// </summary>
    public class CashVoucherPrintService : ICashVoucherPrintService
    {
        private readonly IConfigurationService _configurationService;

        public CashVoucherPrintService(IConfigurationService configurationService)
        {
            _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));
        }

        public void Print(DataTable voucherData)
        {
            PrintReport(new CashTransactionReceipt(), voucherData);
        }

        public void PrintGuideCommissionVoucher(DataTable voucherData)
        {
            PrintReport(new GuideCommissionVoucher(), voucherData);
        }

        private void PrintReport(ReportClass report, DataTable voucherData)
        {
            using (report)
            {
                var printerName = _configurationService.GetLocalPrinterName();
                if (string.IsNullOrWhiteSpace(printerName))
                    throw new InvalidOperationException("No POS printer configured. Set 'LocalPrinterName' in App.config.");

                if (voucherData == null || voucherData.Rows.Count == 0)
                    throw new InvalidOperationException("No receipt data found for printing.");

                report.SetDataSource(voucherData);
                report.PrintOptions.PrinterName = printerName;
                report.PrintToPrinter(1, false, 1, 0);
            }
        }
    }
}
