using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using PointOfSale.Core.Enums;
using PointOfSale.Core.Interfaces.Repositories.Purchasing;
using PointOfSale.Core.Models.Purchasing;

namespace PointOfSale.Infrastructure.Repositories.Purchasing
{
    public class GoodsPurchaseNoteRepository : BaseRepository, IGoodsPurchaseNoteRepository
    {
        public GoodsPurchaseNoteRepository(DatabaseConnection databaseConnection) : base(databaseConnection) { }

        #region Public Method
        public async Task<long> CreateAsync(GoodPurchaseNote goodsPurchaseNote)
        {
            using (var connection = GetConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "[Purchasing].[uspInsertGoodPurchaseNote]";

                AddMainParameters(command, goodsPurchaseNote);
                AddLineItemsParameter(command, goodsPurchaseNote.Lines);
                AddOutputParameter(command);

                await connection.OpenAsync();
                await command.ExecuteNonQueryAsync();

                return Convert.ToInt64(command.Parameters["@PurchaseNoteId"].Value);
            }
        }

        public async Task<int> UpsertDraftPurchaseOrderAsync(GoodPurchaseNote header, IEnumerable<GoodsPurchaseNoteLine> lines)
        {
            if (header == null)
            {
                throw new ArgumentNullException(nameof(header));
            }

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[uspUpsertDraftPurchaseOrder]"))
            {
                AddDraftParameters(command, header);
                AddLineItemsParameter(command, lines ?? new List<GoodsPurchaseNoteLine>(), "@OrderLines");

                await connection.OpenAsync();

                var result = await command.ExecuteScalarAsync();
                return Convert.ToInt32(result);
            }
        }

        public async Task<int> SubmitDraftPurchaseOrderAsync(GoodPurchaseNote header, IEnumerable<GoodsPurchaseNoteLine> lines)
        {
            if (header == null)
            {
                throw new ArgumentNullException(nameof(header));
            }

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[uspSubmitDraftPurchaseOrder]"))
            {
                AddDraftSubmitParameters(command, header);
                AddLineItemsParameter(command, lines ?? new List<GoodsPurchaseNoteLine>(), "@OrderLines");

                await connection.OpenAsync();

                var result = await command.ExecuteScalarAsync();
                return Convert.ToInt32(result);
            }
        }

        public async Task<IEnumerable<GoodPurchaseNote>> GetAllAsync(int branchId, int? supplierId, DateTime? dateFrom, DateTime? dateTo)
        {
            var purchaseNotes = new List<GoodPurchaseNote>();

            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspGetAllGoodsPurchaseNotes]"))
                {
                    command.Parameters.Add("@BranchId", SqlDbType.Int).Value = branchId;
                    command.Parameters.AddWithValue("@SupplierID", (object)supplierId ?? DBNull.Value);
                    command.Parameters.AddWithValue("@DateFrom", (object)dateFrom ?? DBNull.Value);
                    command.Parameters.AddWithValue("@DateTo", (object)dateTo ?? DBNull.Value);

                    await connection.OpenAsync();

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            purchaseNotes.Add(MapPurchaseNote(reader));
                        }
                    }
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("A database error occured while retrieving the POs.", ex);
            }
            return purchaseNotes;
        }
        public async Task<IEnumerable<GoodPurchaseNote>> GetPendingReceiptPOsAsync(int branchId)
        {
            var pendingNotes = new List<GoodPurchaseNote>();

            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspGetPendingPurchaseNotes]"))
                {
                    command.Parameters.Add("@BranchId", SqlDbType.Int).Value = branchId;
                    await connection.OpenAsync();

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            pendingNotes.Add(MapPurchaseNote(reader));
                        }
                    }
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("A database error occurred while retrieving pending POs.", ex);
            }
            return pendingNotes;
        }
        public async Task<IEnumerable<GoodsPurchaseNoteLine>> GetPOLinesAsync(long purchaseNoteId)
        {
            var lines = new List<GoodsPurchaseNoteLine>();

            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspGetPurchaseNoteLines]"))
                {
                    command.Parameters.AddWithValue("@PurchaseNoteId", purchaseNoteId);

                    await connection.OpenAsync();

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            lines.Add(MapPurchaseNoteLine(reader));
                        }
                    }

                    await PopulateMissingPurchaseLineUomIdsAsync(connection, lines);
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException($"A database error occurred while retrieving lines for PO {purchaseNoteId}.", ex);
            }
            return lines;
        }
        public async Task<IEnumerable<GoodsPurchaseNoteLine>> GetPendingPOLinesForGRNAsync(long purchaseNoteId)
        {
            if (purchaseNoteId <= 0)
                throw new ArgumentOutOfRangeException(nameof(purchaseNoteId));

            var lines = new List<GoodsPurchaseNoteLine>();
            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspGetPendingPurchaseNoteLinesForGRN]"))
                {
                    command.Parameters.Add("@PurchaseNoteId", SqlDbType.BigInt).Value = purchaseNoteId;
                    await connection.OpenAsync().ConfigureAwait(false);

                    using (var reader = await command.ExecuteReaderAsync().ConfigureAwait(false))
                    {
                        var pendingOrdinal = reader.GetOrdinal("PendingQuantity");
                        while (await reader.ReadAsync().ConfigureAwait(false))
                        {
                            var line = MapPurchaseNoteLine(reader);
                            line.PendingQuantity = reader.GetDecimal(pendingOrdinal);
                            lines.Add(line);
                        }
                    }

                    await PopulateMissingPurchaseLineUomIdsAsync(connection, lines).ConfigureAwait(false);
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException(
                    $"A database error occurred while retrieving pending GRN lines for PO {purchaseNoteId}.", ex);
            }
            return lines;
        }

        public async Task<DataTable> GetPurchaseOrderReportDataAsync(long purchaseNoteId)
        {
            var dataTable = new DataTable();

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[rptGetPurchaseOrderNote]"))
            {
                command.Parameters.AddWithValue("@TransferId", purchaseNoteId);

                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    // Loads the data directly from the async reader into the generic DataTable
                    dataTable.Load(reader);
                }
            }

            return dataTable;
        }

        public async Task<IEnumerable<GoodPurchaseNote>> GetPOsForApprovalAsync(int branchId, int? supplierId, DateTime? dateFrom, DateTime? dateTo)
        {
            var purchaseNotes = new List<GoodPurchaseNote>();

            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspGetPurchaseNotesForApproval]"))
                {
                    command.Parameters.AddWithValue("@BranchId", branchId);
                    command.Parameters.AddWithValue("@SupplierId", (object)supplierId ?? DBNull.Value);
                    command.Parameters.AddWithValue("@DateFrom", (object)dateFrom ?? DBNull.Value);
                    command.Parameters.AddWithValue("@DateTo", (object)dateTo ?? DBNull.Value);

                    await connection.OpenAsync();

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            purchaseNotes.Add(MapPurchaseNote(reader));
                        }
                    }
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("A database error occurred while retrieving POs for approval.", ex);
            }

            return purchaseNotes;
        }

        public async Task ApproveRejectPOAsync(long purchaseNoteId, bool isApproved, int actionBy, string remarks)
        {
            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[uspApproveRejectPurchaseNote]"))
            {
                command.Parameters.AddWithValue("@PurchaseNoteId", purchaseNoteId);
                command.Parameters.AddWithValue("@IsApproved", isApproved);
                command.Parameters.AddWithValue("@ActionBy", actionBy);
                command.Parameters.AddWithValue("@Remarks", string.IsNullOrWhiteSpace(remarks) ? (object)DBNull.Value : remarks);

                await connection.OpenAsync();
                await command.ExecuteNonQueryAsync();
            }
        }

        public async Task SoftDeletePOAsync(long purchaseNoteId, int deletedBy)
        {
            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[uspSoftDeletePurchaseNote]"))
            {
                command.Parameters.AddWithValue("@PurchaseNoteId", purchaseNoteId);
                command.Parameters.AddWithValue("@DeletedBy", deletedBy);

                await connection.OpenAsync();
                await command.ExecuteNonQueryAsync();
            }
        }

        public async Task SetCancelledAsync(long purchaseNoteId, int userId, string reason)
        {
            // SqlException is not wrapped: the screen shows the procedure's own message.
            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Purchasing].[uspSetPurchaseOrderCancelled]"))
            {
                command.Parameters.Add("@PurchaseNoteId", SqlDbType.Int).Value = checked((int)purchaseNoteId);
                command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                command.Parameters.Add("@Reason", SqlDbType.NVarChar, 500).Value = reason;

                await connection.OpenAsync();
                await command.ExecuteNonQueryAsync();
            }
        }

        public async Task<bool> CancelPurchaseOrderAsync(int poId, int userId)
        {
            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Purchasing].[uspCancelPurchaseOrder]"))
                {
                    command.Parameters.Add("@Id", SqlDbType.Int).Value = poId;
                    command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

                    await connection.OpenAsync();
                    await command.ExecuteNonQueryAsync();
                    return true;
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException($"Unable to cancel purchase order {poId}.", ex);
            }
        }
        #endregion

        #region Private Method
        private void AddMainParameters(SqlCommand command, GoodPurchaseNote note)
        {
            command.Parameters.Add("@BranchId", SqlDbType.Int).Value = note.BranchId;
            command.Parameters.Add("@SupplierId", SqlDbType.Int).Value = note.SupplierId;
            AddDecimalParameter(command, "@SubTotal", note.SubTotal);
            AddDecimalParameter(command, "@DiscountAmount", note.DiscountAmount);
            AddDecimalParameter(command, "@TaxAmount", note.TaxAmount);
            command.Parameters.Add("@Notes", SqlDbType.NVarChar, 500).Value =
                string.IsNullOrWhiteSpace(note.Note) ? (object)DBNull.Value : note.Note.Trim();
            command.Parameters.Add("@OrderBy", SqlDbType.NVarChar, 100).Value =
                string.IsNullOrWhiteSpace(note.OrderBy) ? string.Empty : note.OrderBy.Trim();
            command.Parameters.Add("@OrderDate", SqlDbType.DateTime).Value = note.OrderDate;
            command.Parameters.Add("@ExpectedDeliveryDate", SqlDbType.DateTime).Value =
                note.ExpectedDeliveryDate.HasValue ? (object)note.ExpectedDeliveryDate.Value : DBNull.Value;
            command.Parameters.Add("@CreatedBy", SqlDbType.Int).Value = note.CreatedBy;
        }

        private void AddDraftParameters(SqlCommand command, GoodPurchaseNote note)
        {
            command.Parameters.Add("@Id", SqlDbType.Int).Value = Convert.ToInt32(note.GoodsPurchaseNoteId);
            command.Parameters.Add("@BranchId", SqlDbType.Int).Value = note.BranchId;
            command.Parameters.Add("@SupplierId", SqlDbType.Int).Value =
                note.SupplierId > 0 ? (object)note.SupplierId : DBNull.Value;
            command.Parameters.Add("@PONumber", SqlDbType.VarChar, 50).Value =
                string.IsNullOrWhiteSpace(note.PONumber) ? (object)DBNull.Value : note.PONumber.Trim();
            AddDecimalParameter(command, "@SubTotal", note.SubTotal);
            AddDecimalParameter(command, "@DiscountAmount", note.DiscountAmount);
            AddDecimalParameter(command, "@TaxAmount", note.TaxAmount);
            command.Parameters.Add("@Note", SqlDbType.NVarChar).Value =
                string.IsNullOrWhiteSpace(note.Note) ? (object)DBNull.Value : note.Note.Trim();
            command.Parameters.Add("@Status", SqlDbType.NVarChar, 50).Value =
                string.IsNullOrWhiteSpace(note.Status) ? PurchaseOrderStatus.DRAFT.ToString() : note.Status.Trim();
            command.Parameters.Add("@OrderBy", SqlDbType.VarChar, 100).Value =
                string.IsNullOrWhiteSpace(note.OrderBy) ? string.Empty : note.OrderBy.Trim();
            command.Parameters.Add("@OrderDate", SqlDbType.Date).Value = note.OrderDate.Date;
            command.Parameters.Add("@ExpectedDeliveryDate", SqlDbType.Date).Value =
                note.ExpectedDeliveryDate.HasValue ? (object)note.ExpectedDeliveryDate.Value.Date : DBNull.Value;
            command.Parameters.Add("@CreatedBy", SqlDbType.Int).Value = note.CreatedBy;
        }

        private void AddDraftSubmitParameters(SqlCommand command, GoodPurchaseNote note)
        {
            command.Parameters.Add("@Id", SqlDbType.BigInt).Value = note.GoodsPurchaseNoteId;
            command.Parameters.Add("@BranchId", SqlDbType.Int).Value = note.BranchId;
            command.Parameters.Add("@SupplierId", SqlDbType.Int).Value = note.SupplierId;
            AddDecimalParameter(command, "@SubTotal", note.SubTotal);
            AddDecimalParameter(command, "@DiscountAmount", note.DiscountAmount);
            AddDecimalParameter(command, "@TaxAmount", note.TaxAmount);
            command.Parameters.Add("@Note", SqlDbType.NVarChar).Value =
                string.IsNullOrWhiteSpace(note.Note) ? (object)DBNull.Value : note.Note.Trim();
            command.Parameters.Add("@OrderBy", SqlDbType.NVarChar, 100).Value =
                string.IsNullOrWhiteSpace(note.OrderBy) ? string.Empty : note.OrderBy.Trim();
            command.Parameters.Add("@OrderDate", SqlDbType.Date).Value = note.OrderDate.Date;
            command.Parameters.Add("@ExpectedDeliveryDate", SqlDbType.Date).Value =
                note.ExpectedDeliveryDate.HasValue ? (object)note.ExpectedDeliveryDate.Value.Date : DBNull.Value;
        }

        private void AddLineItemsParameter(SqlCommand command, IEnumerable<GoodsPurchaseNoteLine> lines)
        {
            AddLineItemsParameter(command, lines, "@PurchaseLines");
        }

        private void AddLineItemsParameter(SqlCommand command, IEnumerable<GoodsPurchaseNoteLine> lines, string parameterName)
        {
            var table = new DataTable();
            table.Columns.Add("ProductId", typeof(int));
            table.Columns.Add("UnitMeasureId", typeof(int));
            table.Columns.Add("UnitPrice", typeof(decimal));
            table.Columns.Add("QuantityOrdered", typeof(decimal));
            table.Columns.Add("LineDiscount", typeof(decimal));
            table.Columns.Add("TaxAmount", typeof(decimal));

            foreach (var line in lines)
            {
                table.Rows.Add(
                    line.ProductId,
                    line.UnitMeasureId,
                    line.UnitPrice,
                    line.QuantityOrdered,
                    line.LineDiscount,
                    line.TaxAmount
                );
            }

            var param = command.Parameters.Add(parameterName, SqlDbType.Structured);
            param.TypeName = "Purchasing.GoodsPurchaseNoteLineType";
            param.Value = table;
        }
        private void AddOutputParameter(SqlCommand command)
        {
            var outputParam = new SqlParameter("@PurchaseNoteId", SqlDbType.Int)
            {
                Direction = ParameterDirection.Output
            };
            command.Parameters.Add(outputParam);
        }
        private GoodPurchaseNote MapPurchaseNote(IDataRecord record)
        {
            return new GoodPurchaseNote
            {
                GoodsPurchaseNoteId = GetOptionalValue<long>(record, "Id"),
                BranchId = GetOptionalValue<int>(record, "BranchId"),
                SupplierId = GetOptionalValue<int>(record, "SupplierId"),
                PONumber = GetOptionalValue<string>(record, "PONumber"),
                SupplierName = GetOptionalValue<string>(record, "SupplierName"),
                SubTotal = GetOptionalValue<decimal>(record, "SubTotal"),
                DiscountAmount = GetOptionalValue<decimal>(record, "DiscountAmount"),
                TaxAmount = GetOptionalValue<decimal>(record, "TaxAmount"),
                TotalAmount = GetOptionalValue<decimal>(record, "TotalAmount"),
                Note = GetOptionalValue<string>(record, "Note"),
                Status = GetOptionalValue<string>(record, "Status"),
                OrderBy = GetOptionalValue<string>(record, "OrderBy"),
                OrderDate = GetOptionalValue<DateTime>(record, "OrderDate"),
                ExpectedDeliveryDate = GetOptionalValue<DateTime?>(record, "ExpectedDeliveryDate"),
                CreatedBy = GetOptionalValue<int>(record, "CreatedBy"),
                CreatedDate = GetOptionalValue<DateTime>(record, "CreatedDate"),
                ApprovedBy = GetOptionalValue<int?>(record, "ApprovedBy"),
                ApprovedAt = GetOptionalValue<DateTime?>(record, "ApprovedAt"),
                CancelledBy = GetOptionalValue<int?>(record, "CancelledBy"),
                CancelledAt = GetOptionalValue<DateTime?>(record, "CancelledAt"),
                Username = GetOptionalValue<string>(record, "Username")
            };
        }

        private GoodsPurchaseNoteLine MapPurchaseNoteLine(IDataRecord record)
        {
            var quantityReceived = GetOptionalValue<decimal>(record, "QuantityReceived");
            var alreadyReceivedQuantity = HasColumn(record, "AlreadyReceivedQuantity")
                ? GetValue<decimal>(record, "AlreadyReceivedQuantity")
                : quantityReceived;
            var taxAmount = GetOptionalValue<decimal>(record, "TaxAmount");

            return new GoodsPurchaseNoteLine
            {
                GoodsPurchaseNoteLineId = GetOptionalValue<long>(record, "Id"),
                GoodsPurchaseNoteId = GetOptionalValue<long>(record, "GoodsPurchaseNoteId"),
                ProductId = GetOptionalValue<int>(record, "ProductId"),
                ProductName = GetOptionalValue<string>(record, "ProductName"),
                UnitMeasureId = GetOptionalValue<int>(record, "UnitMeasureId"),
                QuantityOrdered = GetOptionalValue<decimal>(record, "QuantityOrdered"),
                QuantityReceived = quantityReceived,
                AlreadyReceivedQuantity = alreadyReceivedQuantity,
                UnitPrice = GetOptionalValue<decimal>(record, "UnitPrice"),
                LineDiscount = GetOptionalValue<decimal>(record, "LineDiscount"),
                TaxAmount = taxAmount,
                UnitMeasure = GetOptionalValue<string>(record, "UnitMeasureCode"),
                TrackExpiry = GetOptionalValue<bool>(record, "TrackExpiry"),
                IsTaxApplicable = HasColumn(record, "IsTaxApplicable")
                    ? GetValue<bool>(record, "IsTaxApplicable")
                    : taxAmount > 0m
            };
        }

        private async Task PopulateMissingPurchaseLineUomIdsAsync(SqlConnection connection, IList<GoodsPurchaseNoteLine> lines)
        {
            var productIds = lines
                .Where(line => line.UnitMeasureId <= 0 && line.ProductId > 0)
                .Select(line => line.ProductId)
                .Distinct()
                .ToList();

            if (productIds.Count == 0)
            {
                return;
            }

            var parameterNames = productIds
                .Select((_, index) => $"@ProductId{index}")
                .ToList();

            using (var command = connection.CreateCommand())
            {
                command.CommandType = CommandType.Text;
                command.CommandText = $@"
SELECT
    p.Id AS ProductId,
    p.UnitMeasureId,
    um.Code AS UnitMeasureCode
FROM [Inventory].[Product] p
LEFT JOIN [Inventory].[UnitMeasure] um ON um.Id = p.UnitMeasureId
WHERE p.Id IN ({string.Join(", ", parameterNames)});";

                for (var i = 0; i < productIds.Count; i++)
                {
                    command.Parameters.Add(parameterNames[i], SqlDbType.Int).Value = productIds[i];
                }

                var fallbackUnits = new Dictionary<int, ProductUnitMeasureFallback>();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        fallbackUnits[GetValue<int>(reader, "ProductId")] = new ProductUnitMeasureFallback
                        {
                            UnitMeasureId = GetValue<int>(reader, "UnitMeasureId"),
                            UnitMeasureCode = GetOptionalValue<string>(reader, "UnitMeasureCode")
                        };
                    }
                }

                foreach (var line in lines.Where(line => line.UnitMeasureId <= 0))
                {
                    ProductUnitMeasureFallback fallback;
                    if (fallbackUnits.TryGetValue(line.ProductId, out fallback))
                    {
                        line.UnitMeasureId = fallback.UnitMeasureId;

                        if (string.IsNullOrWhiteSpace(line.UnitMeasure))
                        {
                            line.UnitMeasure = fallback.UnitMeasureCode;
                        }
                    }
                }
            }
        }

        private sealed class ProductUnitMeasureFallback
        {
            public int UnitMeasureId { get; set; }
            public string UnitMeasureCode { get; set; }
        }

        private static void AddDecimalParameter(SqlCommand command, string name, decimal value)
        {
            var parameter = command.Parameters.Add(name, SqlDbType.Decimal);
            parameter.Precision = 18;
            parameter.Scale = 2;
            parameter.Value = value;
        }

        private T GetOptionalValue<T>(IDataRecord record, string columnName)
        {
            return HasColumn(record, columnName) ? GetValue<T>(record, columnName) : default(T);
        }

        private bool HasColumn(IDataRecord record, string columnName)
        {
            for (var i = 0; i < record.FieldCount; i++)
            {
                if (string.Equals(record.GetName(i), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        #endregion
    }
}
