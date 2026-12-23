using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Models.Sales;

namespace PointOfSale.Core.Interfaces.Repositories.Sales
{
    public interface IGuideRepository
    {
        Task<IReadOnlyList<Guide>> GetActiveAsync();
        Task<int> CreateAsync(Guide guide);

        Task<IReadOnlyList<GuideCommissionQueueRowDto>> GetCommissionQueueAsync(GuideCommissionFilterDto filter);
        Task<IReadOnlyList<GuideCommissionSettlementDto>> GetSettlementsAsync(long guideCommissionId);
        Task LinkGuideAsync(long guideCommissionId, int guideId, int branchId);
        Task<GuideOffsetSaleDto> FindOffsetSaleAsync(string invoiceOrSalesId, int branchId);
        Task<GuideCommissionSettleResultDto> SettleAsync(GuideCommissionSettleRequestDto request);

        /// <summary>Runs [Sales].[uspGetGuideCommissionVoucherReport] for the Crystal voucher datasource.</summary>
        DataTable GetVoucherReportData(long settlementId);
    }
}
