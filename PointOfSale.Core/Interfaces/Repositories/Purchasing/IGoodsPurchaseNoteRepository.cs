using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using PointOfSale.Core.Models.Purchasing;

namespace PointOfSale.Core.Interfaces.Repositories.Purchasing
{
    public interface IGoodsPurchaseNoteRepository
    {
        Task<long> CreateAsync(GoodPurchaseNote goodsPurchaseNote);
        Task<int> UpsertDraftPurchaseOrderAsync(GoodPurchaseNote header, IEnumerable<GoodsPurchaseNoteLine> lines);
        Task<int> SubmitDraftPurchaseOrderAsync(GoodPurchaseNote header, IEnumerable<GoodsPurchaseNoteLine> lines);
        Task<IEnumerable<GoodPurchaseNote>> GetAllAsync(int branchId, int? supplierId, DateTime? dateFrom, DateTime? dateTo);

        Task<IEnumerable<GoodPurchaseNote>> GetPendingReceiptPOsAsync(int branchId);
        Task<IEnumerable<GoodsPurchaseNoteLine>> GetPOLinesAsync(long purchaseNoteId);
        Task<IEnumerable<GoodsPurchaseNoteLine>> GetPendingPOLinesForGRNAsync(long purchaseNoteId);
        Task<DataTable> GetPurchaseOrderReportDataAsync(long purchaseNoteId);

        Task<IEnumerable<GoodPurchaseNote>> GetPOsForApprovalAsync(int branchId, int? supplierId, DateTime? dateFrom, DateTime? dateTo);
        Task ApproveRejectPOAsync(long purchaseNoteId, bool isApproved, int actionBy, string remarks);
        Task<bool> CancelPurchaseOrderAsync(int poId, int userId);
        Task SetCancelledAsync(long purchaseNoteId, int userId, string reason);
        Task SoftDeletePOAsync(long purchaseNoteId, int deletedBy);
    }
}
