using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Threading.Tasks;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;

namespace PointOfSale.Infrastructure.Repositories.Sales
{
    public class GuideRepository : BaseRepository, IGuideRepository
    {
        public GuideRepository(DatabaseConnection databaseConnection) : base(databaseConnection) { }

        public async Task<IReadOnlyList<Guide>> GetActiveAsync()
        {
            const string sql = @"
SELECT [Id], [Name], [Phone], [VehicleNumber], [BankDetails], [IsActive], [CreatedAt]
FROM [Sales].[Guide]
WHERE [IsActive] = 1
ORDER BY [Name], [VehicleNumber];";

            var guides = new List<Guide>();
            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        guides.Add(new Guide
                        {
                            Id = GetValue<int>(reader, "Id"),
                            Name = GetValue<string>(reader, "Name"),
                            Phone = GetValue<string>(reader, "Phone"),
                            VehicleNumber = GetValue<string>(reader, "VehicleNumber"),
                            BankDetails = GetValue<string>(reader, "BankDetails"),
                            IsActive = GetValue<bool>(reader, "IsActive"),
                            CreatedAt = GetValue<DateTime>(reader, "CreatedAt")
                        });
                    }
                }
            }

            return guides;
        }

        public async Task<int> CreateAsync(Guide guide)
        {
            if (guide == null) throw new ArgumentNullException(nameof(guide));
            if (string.IsNullOrWhiteSpace(guide.Name)) throw new ArgumentException("Guide name is required.", nameof(guide));

            const string sql = @"
INSERT INTO [Sales].[Guide]
    ([Name], [Phone], [VehicleNumber], [BankDetails], [IsActive], [CreatedAt])
OUTPUT INSERTED.[Id]
VALUES
    (@Name, @Phone, @VehicleNumber, @BankDetails, @IsActive, GETDATE());";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@Name", SqlDbType.NVarChar, 200).Value = guide.Name.Trim();
                command.Parameters.Add("@Phone", SqlDbType.NVarChar, 50).Value = DbValue(guide.Phone);
                command.Parameters.Add("@VehicleNumber", SqlDbType.NVarChar, 50).Value = DbValue(guide.VehicleNumber);
                command.Parameters.Add("@BankDetails", SqlDbType.NVarChar, -1).Value = DbValue(guide.BankDetails);
                command.Parameters.Add("@IsActive", SqlDbType.Bit).Value = guide.IsActive;
                await connection.OpenAsync();
                return Convert.ToInt32(await command.ExecuteScalarAsync());
            }
        }

        public async Task<IReadOnlyList<GuideCommissionQueueRowDto>> GetCommissionQueueAsync(GuideCommissionFilterDto filter)
        {
            if (filter == null) throw new ArgumentNullException(nameof(filter));

            const string sql = @"
SELECT
    gc.[Id], gc.[SalesId], s.[InvoiceNumber], s.[SalesDate],
    gc.[GuideId], g.[Name] AS [GuideName], g.[VehicleNumber] AS [GuideVehicleNumber],
    gc.[GuideReferenceNote], gc.[CommissionPercent], gc.[CommissionAmount], gc.[SettledAmount], gc.[Status],
    ISNULL(st.[Cnt], 0) AS [SettlementCount], st.[LastId] AS [LastSettlementId]
FROM [Sales].[GuideCommission] gc
INNER JOIN [Sales].[Sales] s ON s.[Id] = gc.[SalesId]
LEFT JOIN [Sales].[Guide] g ON g.[Id] = gc.[GuideId]
OUTER APPLY (SELECT COUNT(*) AS [Cnt], MAX(x.[Id]) AS [LastId]
             FROM [Sales].[GuideCommissionSettlement] x WHERE x.[GuideCommissionId] = gc.[Id]) st
WHERE gc.[BranchId] = @BranchId
  AND s.[SalesDate] >= @FromDate AND s.[SalesDate] < @ToDateExclusive
  AND (@Status = 'ALL' OR gc.[Status] = @Status)
  AND (@Search IS NULL
       OR CAST(gc.[SalesId] AS NVARCHAR(30)) = @Search
       OR s.[InvoiceNumber] LIKE '%' + @Search + '%'
       OR gc.[GuideReferenceNote] LIKE '%' + @Search + '%'
       OR g.[Name] LIKE '%' + @Search + '%'
       OR g.[VehicleNumber] LIKE '%' + @Search + '%')
ORDER BY s.[SalesDate] DESC, gc.[Id] DESC;";

            var status = string.IsNullOrWhiteSpace(filter.Status) ? GuideCommissionStatuses.All : filter.Status.Trim().ToUpperInvariant();
            var search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();

            var rows = new List<GuideCommissionQueueRowDto>();
            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = filter.BranchId;
                command.Parameters.Add("@FromDate", SqlDbType.DateTime2).Value = filter.FromDate.Date;
                command.Parameters.Add("@ToDateExclusive", SqlDbType.DateTime2).Value = filter.ToDate.Date.AddDays(1);
                command.Parameters.Add("@Status", SqlDbType.NVarChar, 40).Value = status;
                command.Parameters.Add("@Search", SqlDbType.NVarChar, 200).Value = (object)search ?? DBNull.Value;

                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        rows.Add(new GuideCommissionQueueRowDto
                        {
                            Id = GetValue<long>(reader, "Id"),
                            SalesId = GetValue<long>(reader, "SalesId"),
                            InvoiceNumber = GetValue<string>(reader, "InvoiceNumber"),
                            SalesDate = GetValue<DateTime>(reader, "SalesDate"),
                            GuideId = GetValue<int?>(reader, "GuideId"),
                            GuideName = GetValue<string>(reader, "GuideName"),
                            GuideVehicleNumber = GetValue<string>(reader, "GuideVehicleNumber"),
                            GuideReferenceNote = GetValue<string>(reader, "GuideReferenceNote"),
                            CommissionPercent = GetValue<decimal>(reader, "CommissionPercent"),
                            CommissionAmount = GetValue<decimal>(reader, "CommissionAmount"),
                            SettledAmount = GetValue<decimal>(reader, "SettledAmount"),
                            Status = GetValue<string>(reader, "Status"),
                            SettlementCount = GetValue<int>(reader, "SettlementCount"),
                            LastSettlementId = GetValue<long?>(reader, "LastSettlementId")
                        });
                    }
                }
            }

            return rows;
        }

        public async Task<IReadOnlyList<GuideCommissionSettlementDto>> GetSettlementsAsync(long guideCommissionId)
        {
            const string sql = @"
SELECT [Id], [GuideCommissionId], [VoucherNumber], [SettlementType], [Amount], [OffsetSalesId],
       [BankReference], [ShiftId], [PaidBy], [PaidAt], [Note]
FROM [Sales].[GuideCommissionSettlement]
WHERE [GuideCommissionId] = @GuideCommissionId
ORDER BY [Id];";

            var list = new List<GuideCommissionSettlementDto>();
            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@GuideCommissionId", SqlDbType.BigInt).Value = guideCommissionId;
                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        list.Add(new GuideCommissionSettlementDto
                        {
                            Id = GetValue<long>(reader, "Id"),
                            GuideCommissionId = GetValue<long>(reader, "GuideCommissionId"),
                            VoucherNumber = GetValue<string>(reader, "VoucherNumber"),
                            SettlementType = GetValue<string>(reader, "SettlementType"),
                            Amount = GetValue<decimal>(reader, "Amount"),
                            OffsetSalesId = GetValue<long?>(reader, "OffsetSalesId"),
                            BankReference = GetValue<string>(reader, "BankReference"),
                            ShiftId = GetValue<int?>(reader, "ShiftId"),
                            PaidBy = GetValue<int>(reader, "PaidBy"),
                            PaidAt = GetValue<DateTime>(reader, "PaidAt"),
                            Note = GetValue<string>(reader, "Note")
                        });
                    }
                }
            }

            return list;
        }

        public async Task LinkGuideAsync(long guideCommissionId, int guideId, int branchId)
        {
            // Only NULL-guide rows may be linked; a guide already on a commission is never overwritten.
            const string sql = @"
UPDATE [Sales].[GuideCommission]
SET [GuideId] = @GuideId
WHERE [Id] = @Id AND [BranchId] = @BranchId AND [GuideId] IS NULL
  AND EXISTS (SELECT 1 FROM [Sales].[Guide] WHERE [Id] = @GuideId AND [IsActive] = 1);";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@Id", SqlDbType.BigInt).Value = guideCommissionId;
                command.Parameters.Add("@GuideId", SqlDbType.Int).Value = guideId;
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = branchId;
                await connection.OpenAsync();
                if (await command.ExecuteNonQueryAsync() == 0)
                    throw new InvalidOperationException("The commission already has a guide, was not found, or the guide is inactive.");
            }
        }

        public async Task<GuideOffsetSaleDto> FindOffsetSaleAsync(string invoiceOrSalesId, int branchId)
        {
            if (string.IsNullOrWhiteSpace(invoiceOrSalesId)) return null;

            const string sql = @"
SELECT TOP (1) s.[Id], s.[InvoiceNumber], s.[SalesDate], ISNULL(s.[NetAmount], 0) AS [NetAmount],
       ISNULL((SELECT SUM(x.[Amount]) FROM [Sales].[GuideCommissionSettlement] x WHERE x.[OffsetSalesId] = s.[Id]), 0) AS [Used]
FROM [Sales].[Sales] s
WHERE s.[BranchId] = @BranchId AND s.[Status] = 'COMPLETED'
  AND (s.[InvoiceNumber] = @Key OR CAST(s.[Id] AS NVARCHAR(30)) = @Key);";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = branchId;
                command.Parameters.Add("@Key", SqlDbType.NVarChar, 100).Value = invoiceOrSalesId.Trim();
                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    if (!await reader.ReadAsync()) return null;
                    return new GuideOffsetSaleDto
                    {
                        SalesId = GetValue<long>(reader, "Id"),
                        InvoiceNumber = GetValue<string>(reader, "InvoiceNumber"),
                        SalesDate = GetValue<DateTime>(reader, "SalesDate"),
                        NetAmount = GetValue<decimal>(reader, "NetAmount"),
                        AlreadyOffsetAmount = GetValue<decimal>(reader, "Used")
                    };
                }
            }
        }

        public async Task<GuideCommissionSettleResultDto> SettleAsync(GuideCommissionSettleRequestDto request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Sales].[uspSettleGuideCommission]"))
                {
                    command.Parameters.Add("@GuideCommissionId", SqlDbType.BigInt).Value = request.GuideCommissionId;
                    command.Parameters.Add("@SettlementType", SqlDbType.NVarChar, 40).Value = request.SettlementType;
                    var amount = command.Parameters.Add("@Amount", SqlDbType.Decimal);
                    amount.Precision = 18; amount.Scale = 2; amount.Value = request.Amount;
                    command.Parameters.Add("@PaidBy", SqlDbType.Int).Value = request.PaidBy;
                    command.Parameters.Add("@BranchId", SqlDbType.Int).Value = request.BranchId;
                    command.Parameters.Add("@ShiftId", SqlDbType.Int).Value = (object)request.ShiftId ?? DBNull.Value;
                    command.Parameters.Add("@OffsetSalesId", SqlDbType.BigInt).Value = (object)request.OffsetSalesId ?? DBNull.Value;
                    command.Parameters.Add("@BankReference", SqlDbType.NVarChar, 200).Value = DbValue(request.BankReference);
                    command.Parameters.Add("@FromCashDrawer", SqlDbType.Bit).Value = request.FromCashDrawer;
                    command.Parameters.Add("@Note", SqlDbType.NVarChar, 500).Value = DbValue(request.Note);

                    var settlementId = command.Parameters.Add("@SettlementId", SqlDbType.BigInt);
                    settlementId.Direction = ParameterDirection.Output;
                    var voucher = command.Parameters.Add("@VoucherNumber", SqlDbType.NVarChar, 100);
                    voucher.Direction = ParameterDirection.Output;
                    var remaining = command.Parameters.Add("@RemainingAmount", SqlDbType.Decimal);
                    remaining.Precision = 18; remaining.Scale = 2; remaining.Direction = ParameterDirection.Output;
                    var status = command.Parameters.Add("@NewStatus", SqlDbType.NVarChar, 40);
                    status.Direction = ParameterDirection.Output;

                    await connection.OpenAsync();
                    await command.ExecuteNonQueryAsync();

                    return new GuideCommissionSettleResultDto
                    {
                        SettlementId = Convert.ToInt64(settlementId.Value),
                        VoucherNumber = Convert.ToString(voucher.Value),
                        RemainingAmount = Convert.ToDecimal(remaining.Value),
                        NewStatus = Convert.ToString(status.Value)
                    };
                }
            }
            catch (SqlException ex) when (ex.Number >= 52001 && ex.Number <= 52016)
            {
                // Business-rule errors raised by the SP are already user-readable.
                throw new InvalidOperationException(ex.Message, ex);
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("A database error occurred while settling the guide commission.", ex);
            }
        }

        public DataTable GetVoucherReportData(long settlementId)
        {
            var table = new DataTable();
            try
            {
                using (var connection = GetConnection())
                using (var command = CreateCommand(connection, "[Sales].[uspGetGuideCommissionVoucherReport]"))
                {
                    command.Parameters.Add("@SettlementId", SqlDbType.BigInt).Value = settlementId;
                    connection.Open();
                    using (var reader = command.ExecuteReader())
                    {
                        table.Load(reader);
                    }
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("A database error occurred while loading the guide commission voucher.", ex);
            }

            return table;
        }

        private static object DbValue(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? (object)DBNull.Value : value.Trim();
        }
    }
}
