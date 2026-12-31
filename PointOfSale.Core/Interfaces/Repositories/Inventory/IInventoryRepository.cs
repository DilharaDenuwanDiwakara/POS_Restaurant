using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Models.Inventory;

namespace PointOfSale.Core.Interfaces.Repositories.Inventory
{
    public interface IInventoryRepository
    {
        Task<long> CreateStockTransferAsync(StockTransfer transfer);
        Task ImportOpeningStockAsync(List<OpenStockItemDto> items, int userId, int locationId = 1);
        string SaveOpeningStock(int locationId, int userId, DateTime openingDate, List<OpeningStockItemModel> stockItems);
        Task<string> SaveOpeningStockAsync(int locationId, int userId, DateTime openingDate, List<OpeningStockItemDto> items);
        Task<IEnumerable<Location>> GetLocationsByBranchAsync(int branchId);
        Task<IEnumerable<StockTransfer>> GetAllStockTransfersAsync(int branchId, DateTime? dateFrom, DateTime? dateTo);
        Task<IEnumerable<StockTransferLine>> GetStockTransferLinesAsync(long transferId);
        Task<DataTable> GetStockTransferNoteReportAsync(long transferId);
        Task<decimal> GetRetailItemStockAsync(int branchId, int variantId, int locationId);
        Task<IDictionary<int, decimal>> GetRetailItemStockByVariantAsync(int branchId, IEnumerable<int> variantIds, int locationId);
        Task<List<ProvisioningInputBatch>> GetProvisioningInputBatchesAsync(int locationId, int productId);
        Task ProcessItemProvisioningAsync(int branchId, int locationId, int inputProductId, int inputUnitId, long? inputBatchId, decimal inputQty, decimal inputUnitCost, int createdBy, List<ProvisioningOutputModel> outputLines, bool allowWeightGain);
        Task<List<ProvisioningYieldModel>> GetProvisioningYieldReportAsync(int locationId, DateTime fromDate, DateTime toDate);
        Task<List<ProvisioningYieldDetailModel>> GetProvisioningYieldDetailsAsync(string provisionNumber);
    }
}
