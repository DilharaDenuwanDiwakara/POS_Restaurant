using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;

namespace PointOfSale.Infrastructure.Repositories.Sales
{
    public class SalesRepository : BaseRepository, ISalesRepository
    {
        public SalesRepository(DatabaseConnection dbConnection) : base(dbConnection) { }

        #region Public method
        public async Task<BankPromoWithExclusionsDto> GetBankPromoWithExclusionsAsync(string binPrefix)
        {
            if (binPrefix == null)
                throw new ArgumentNullException(nameof(binPrefix));
            if ((binPrefix.Length < 6 || binPrefix.Length > 8) || binPrefix.Any(c => c < '0' || c > '9'))
                throw new ArgumentException("BIN prefix must contain 6 to 8 ASCII digits.", nameof(binPrefix));

            const string sql = @"
SELECT bp.[Id] AS BankPromotionId, bp.[BankId], bp.[PromoName],
       bp.[DiscountPercentage], bp.[MinBillAmount], bp.[MaxBillAmount], ev.[Id] AS [VariantId], UPPER(LTRIM(RTRIM(bm.[CardType]))) AS CardType,
       UPPER(LTRIM(RTRIM(bm.[CardBrand]))) AS CardBrand, UPPER(LTRIM(RTRIM(bp.[RequiredCardType]))) AS RequiredCardType
FROM [System].[BankBINMapping] bm
INNER JOIN [Sales].[BankPromotion] bp ON bp.[BankId] = bm.[BankId]
LEFT JOIN [Restaurant].[Variant] ev ON ev.[IsDiscountExcluded] = 1
WHERE bm.[BINPrefix] = @BINPrefix
  AND bm.[IsActive] = 1
  AND bp.[IsActive] = 1
  AND GETDATE() >= bp.[ValidFrom]
  AND GETDATE() <= bp.[ValidTo]
  AND (UPPER(LTRIM(RTRIM(bp.[RequiredCardType]))) = 'ALL'
       OR UPPER(LTRIM(RTRIM(bp.[RequiredCardType]))) = UPPER(LTRIM(RTRIM(bm.[CardType]))))
ORDER BY bp.[Id], ev.[Id];";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.Parameters.Add("@BINPrefix", SqlDbType.VarChar, 8).Value = binPrefix;
                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    BankPromoWithExclusionsDto promotion = null;
                    while (await reader.ReadAsync())
                    {
                        var promotionId = GetValue<int>(reader, "BankPromotionId");
                        if (promotion == null)
                        {
                            promotion = new BankPromoWithExclusionsDto
                            {
                                BankPromotionId = promotionId,
                                BankId = GetValue<int>(reader, "BankId"),
                                PromoName = GetValue<string>(reader, "PromoName"),
                                DiscountPercentage = GetValue<decimal>(reader, "DiscountPercentage"),
                                MinBillAmount = reader.IsDBNull(reader.GetOrdinal("MinBillAmount")) ? (decimal?)null : reader.GetDecimal(reader.GetOrdinal("MinBillAmount")),
                                MaxBillAmount = reader.IsDBNull(reader.GetOrdinal("MaxBillAmount")) ? (decimal?)null : reader.GetDecimal(reader.GetOrdinal("MaxBillAmount")),
                                CardType = GetValue<string>(reader, "CardType"),
                                CardBrand = GetValue<string>(reader, "CardBrand"),
                                RequiredCardType = GetValue<string>(reader, "RequiredCardType")
                            };
                        }
                        else if (promotion.BankPromotionId != promotionId)
                        {
                            throw new InvalidOperationException("Multiple active bank promotions match the BIN prefix.");
                        }

                        var variantOrdinal = reader.GetOrdinal("VariantId");
                        if (!reader.IsDBNull(variantOrdinal))
                            promotion.ExcludedVariantIds.Add(reader.GetInt32(variantOrdinal));
                    }

                    return promotion;
                }
            }
        }

        public async Task<long> CreateAsync(Sale sale)
        {
            if (sale.Lines != null && sale.Lines.Any())
            {
                sale.TaxAmount = sale.Lines.Sum(l => l.TaxAmount);

                // If you also added SSCL property to your Sale object, sum it here too:
                // sale.SsclAmount = sale.Lines.Sum(l => l.SsclAmount); 
            }
            using (var connection = GetConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "[Sales].[uspInsertSales]";
                command.CommandTimeout = 60;

                AddMainParameters(command, sale);
                AddLineItemsParameter(command, sale.Lines);
                AddPaymentsParameter(command, sale.Payments);
                AddOutputParameter(command);

                await connection.OpenAsync();
                await command.ExecuteNonQueryAsync();

                var salesIdValue = command.Parameters["@SalesId"].Value;
                if (salesIdValue == DBNull.Value || Convert.ToInt64(salesIdValue) <= 0)
                    throw new InvalidOperationException("The sale was not saved. The database did not return a valid sales id.");

                return Convert.ToInt64(salesIdValue);
            }
        }

        public async Task<int> HoldSaleAsync(HoldSaleRequestDto dto)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Sales].[uspHoldSale]"))
            {
                command.CommandTimeout = 60;

                AddHoldSaleParameters(command, dto);
                AddLineItemsParameter(command, dto.Lines);

                var outputParam = new SqlParameter("@SalesId", SqlDbType.Int)
                {
                    Direction = ParameterDirection.Output
                };
                command.Parameters.Add(outputParam);

                await connection.OpenAsync();
                // Hold and promotion metadata must commit together. A failed metadata update
                // must never leave a discounted invoice without its payment restrictions.
                using (var transaction = connection.BeginTransaction())
                {
                    command.Transaction = transaction;
                    await command.ExecuteNonQueryAsync();
                    var salesIdValue = outputParam.Value;
                    if (salesIdValue == DBNull.Value || Convert.ToInt32(salesIdValue) <= 0)
                        throw new InvalidOperationException("The sale was not held. The database did not return a valid sales id.");
                    var salesId = Convert.ToInt32(salesIdValue);
                    using (var metadata = new SqlCommand(@"
UPDATE [Sales].[Sales] SET PromoType=@PromoType, PromoBankId=@PromoBankId,
    BankPromotionId=@BankPromotionId, BankDiscountAmount=@BankDiscountAmount
WHERE Id=@SalesId;", connection, transaction))
                    {
                        metadata.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;
                        metadata.Parameters.Add("@PromoType", SqlDbType.VarChar, 20).Value = (object)dto.PromoType ?? DBNull.Value;
                        metadata.Parameters.Add("@PromoBankId", SqlDbType.Int).Value = (object)dto.PromoBankId ?? DBNull.Value;
                        metadata.Parameters.Add("@BankPromotionId", SqlDbType.Int).Value = (object)dto.BankPromotionId ?? DBNull.Value;
                        var amount = metadata.Parameters.Add("@BankDiscountAmount", SqlDbType.Decimal);
                        amount.Precision = 18;
                        amount.Scale = 2;
                        amount.Value = dto.BankDiscountAmount;
                        await metadata.ExecuteNonQueryAsync();
                    }
                    transaction.Commit();
                    return salesId;
                }
            }
        }

        public async Task<bool> FinalizeSaleAsync(FinalizeSaleRequestDto dto)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            ValidateGuideCommission(dto.GuideCommission);

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Sales].[uspFinalizeSale]"))
            {
                command.CommandTimeout = 60;

                command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = dto.SalesId;
                command.Parameters.Add("@CustomerId", SqlDbType.Int).Value = (object)dto.CustomerId ?? DBNull.Value;
                command.Parameters.Add("@CashGiven", SqlDbType.Decimal).Value = dto.CashGiven;
                command.Parameters.Add("@CreatedBy", SqlDbType.Int).Value = dto.CreatedBy;
                command.Parameters.Add("@RedeemPoints", SqlDbType.Int).Value = dto.RedeemPoints;
                AddPaymentsParameter(command, dto.Payments);

                await connection.OpenAsync();
                using (var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    command.Transaction = transaction;
                    try
                    {
                        await command.ExecuteNonQueryAsync();

                        if (dto.GuideCommission != null)
                            await InsertGuideCommissionAsync(connection, transaction, dto);

                        transaction.Commit();
                        return true;
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        private static void ValidateGuideCommission(GuideCommissionAccrualRequestDto commission)
        {
            if (commission == null)
                return;

            if (commission.CommissionPercent <= 0m || commission.CommissionPercent > 100m)
                throw new ArgumentOutOfRangeException(nameof(commission.CommissionPercent), "Guide commission must be greater than 0 and no more than 100 percent.");
            if (commission.EligibleBase < 0m)
                throw new ArgumentOutOfRangeException(nameof(commission.EligibleBase));
            if (commission.BranchId <= 0)
                throw new ArgumentOutOfRangeException(nameof(commission.BranchId));
            if (!commission.GuideId.HasValue && string.IsNullOrWhiteSpace(commission.GuideReferenceNote))
                throw new InvalidOperationException("Select a guide or enter a guide note/reference.");
            if ((commission.GuideReferenceNote ?? string.Empty).Trim().Length > 200)
                throw new InvalidOperationException("Guide note/reference cannot exceed 200 characters.");
        }

        private static async Task InsertGuideCommissionAsync(
            SqlConnection connection,
            SqlTransaction transaction,
            FinalizeSaleRequestDto dto)
        {
            const string sql = @"
DECLARE @SaleTotal DECIMAL(18,2), @BillDiscount DECIMAL(18,2), @SaleBranchId INT;

SELECT @SaleTotal = ISNULL([SubTotal], 0),
       @BillDiscount = ISNULL([DiscountAmount], 0),
       @SaleBranchId = [BranchId]
FROM [Sales].[Sales] WITH (UPDLOCK, HOLDLOCK)
WHERE [Id] = @SalesId;

IF @SaleTotal IS NULL
    THROW 50000, 'The finalized sale could not be found for guide commission accrual.', 1;

IF @BillDiscount > 0
    THROW 50000, 'A sale cannot have both a bill discount and a guide commission.', 1;

IF @SaleBranchId <> @BranchId
    THROW 50000, 'The guide commission branch does not match the sale branch.', 1;

IF EXISTS (SELECT 1 FROM [Sales].[GuideCommission] WITH (UPDLOCK, HOLDLOCK) WHERE [SalesId] = @SalesId)
    THROW 50000, 'A guide commission already exists for this sale.', 1;

DECLARE @EligibleBase DECIMAL(18,2) = ROUND(@SaleTotal - @BillDiscount, 2);
DECLARE @CommissionAmount DECIMAL(18,2) = ROUND(@EligibleBase * (@CommissionPercent / 100.0), 2);

INSERT INTO [Sales].[GuideCommission]
    ([SalesId], [GuideId], [GuideReferenceNote], [BranchId], [CommissionPercent],
     [CommissionAmount], [SettledAmount], [Status], [CreatedBy], [CreatedAt])
VALUES
    (@SalesId, @GuideId, @GuideReferenceNote, @BranchId, @CommissionPercent,
     @CommissionAmount, 0.00, 'PENDING', @CreatedBy, GETDATE());";

            var commission = dto.GuideCommission;
            using (var command = new SqlCommand(sql, connection, transaction))
            {
                command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = dto.SalesId;
                command.Parameters.Add("@GuideId", SqlDbType.Int).Value = (object)commission.GuideId ?? DBNull.Value;
                command.Parameters.Add("@GuideReferenceNote", SqlDbType.NVarChar, 200).Value =
                    string.IsNullOrWhiteSpace(commission.GuideReferenceNote)
                        ? (object)DBNull.Value
                        : commission.GuideReferenceNote.Trim();
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = commission.BranchId;
                var percent = command.Parameters.Add("@CommissionPercent", SqlDbType.Decimal);
                percent.Precision = 9;
                percent.Scale = 4;
                percent.Value = commission.CommissionPercent;
                command.Parameters.Add("@CreatedBy", SqlDbType.Int).Value = dto.CreatedBy;
                await command.ExecuteNonQueryAsync();
            }
        }

        public async Task<List<SalesListDto>> GetUnpaidSalesAsync(int branchId)
        {
            var list = new List<SalesListDto>();

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Sales].[uspGetHeldSalesForRecall]"))
            {
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = branchId;

                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        list.Add(new SalesListDto
                        {
                            SalesId = GetValue<long>(reader, "SalesId"),
                            InvoiceNumber = GetValue<string>(reader, "InvoiceNumber"),
                            SalesDate = GetValue<DateTime>(reader, "SalesDate"),
                            CustomerName = GetValue<string>(reader, "CustomerName"),
                            TotalAmount = GetValue<decimal>(reader, "TotalAmount"),
                            Discount = GetValue<decimal>(reader, "Discount"),
                            NetAmount = GetValue<decimal>(reader, "NetAmount"),
                            PaymentStatus = GetValue<string>(reader, "PaymentStatus")
                        });
                    }
                }
            }

            return list;
        }

        public async Task<RecalledSaleDto> GetSaleForRecallAsync(long salesId)
        {
            RecalledSaleDto sale = null;

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Sales].[uspRecallHeldSale]"))
            {
                command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;

                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    if (!await reader.ReadAsync())
                        return null;

                    sale = new RecalledSaleDto
                    {
                        SalesId = GetValue<long>(reader, "SalesId"),
                        InvoiceNumber = GetValue<string>(reader, "InvoiceNumber"),
                        CustomerId = GetValue<int?>(reader, "CustomerId"),
                        TotalAmount = GetValue<decimal>(reader, "TotalAmount"),
                        Discount = GetValue<decimal>(reader, "Discount"),
                        TaxAmount = GetValue<decimal>(reader, "TaxAmount"),
                        ServiceChargeAmount = GetValue<decimal>(reader, "ServiceChargeAmount"),
                        OrderId = GetValue<long?>(reader, "OrderId"),
                        ShiftId = GetValue<int?>(reader, "ShiftId")
                    };

                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            sale.Lines.Add(new RecalledSaleLineDto
                            {
                                ProductId = GetValue<int>(reader, "ProductId"),
                                ProductName = GetValue<string>(reader, "ProductName"),
                                Quantity = GetValue<decimal>(reader, "Quantity"),
                                UnitPrice = GetValue<decimal>(reader, "UnitPrice"),
                                DiscountAmount = GetValue<decimal>(reader, "DiscountAmount"),
                                TaxAmount = GetValue<decimal>(reader, "TaxAmount")
                            });
                        }
                    }
                }
            }

            // Load promotion metadata independently of the legacy recall procedure's shape.
            if (sale != null)
            {
                using (var connection = GetConnection())
                using (var command = new SqlCommand(@"
SELECT PromoType, PromoBankId, BankPromotionId, BankDiscountAmount
FROM [Sales].[Sales] WHERE Id=@SalesId;", connection))
                {
                    command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;
                    await connection.OpenAsync();
                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        if (await reader.ReadAsync())
                        {
                            sale.PromoType = GetValue<string>(reader, "PromoType");
                            sale.PromoBankId = GetValue<int?>(reader, "PromoBankId");
                            sale.BankPromotionId = GetValue<int?>(reader, "BankPromotionId");
                            sale.BankDiscountAmount = GetValue<decimal>(reader, "BankDiscountAmount");
                        }
                    }
                }
            }
            return sale;
        }

        public DataTable GetInvoiceData(long salesId)
        {
            DataTable dt = new DataTable();
            using (var conn = GetConnection())
            using (var cmd = CreateCommand(conn, "[Sales].[uspGetSalesInvoice]"))
            {
                cmd.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    dt.Load(reader);
                }
            }
            return SortByNumericItemCodeIfAvailable(dt);
        }

        public DataTable GetSettlementReceiptData(long salesId)
        {
            const string storedProcedureName = "[Sales].[uspGetSettlementReceipt]";

            var dataTable = new DataTable();
            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, storedProcedureName))
            {
                command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;

                using (var adapter = new SqlDataAdapter(command))
                {
                    adapter.Fill(dataTable);
                }
            }

            dataTable.TableName = storedProcedureName;
            return dataTable;
        }

        public async Task<List<SalesListDto>> GetSalesListAsync(DateTime from, DateTime to, int? branchId, string paymentType)
        {
            var list = new List<SalesListDto>();

            using (var connection = GetConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "[Sales].[uspGetSalesList]";

                // Parameters
                command.Parameters.AddWithValue("@FromDate", from);
                command.Parameters.AddWithValue("@ToDate", to);
                command.Parameters.AddWithValue("@BranchId", (object)branchId ?? DBNull.Value);

                // Handle "All" or null logic for PaymentType
                object pType = string.IsNullOrEmpty(paymentType) || paymentType == "All"
                               ? (object)DBNull.Value
                               : NormalizePaymentTypeFilter(paymentType);
                command.Parameters.AddWithValue("@PaymentType", pType);

                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    var salesIdOrdinal = reader.GetOrdinal("SalesId");
                    var invoiceNumberOrdinal = reader.GetOrdinal("InvoiceNumber");
                    var salesDateOrdinal = reader.GetOrdinal("SalesDate");
                    var customerNameOrdinal = reader.GetOrdinal("CustomerName");
                    var salesPersonOrdinal = reader.GetOrdinal("SalesPerson");
                    var totalAmountOrdinal = reader.GetOrdinal("TotalAmount");
                    var discountOrdinal = reader.GetOrdinal("Discount");
                    var taxAmountOrdinal = reader.GetOrdinal("TaxAmount");
                    var netAmountOrdinal = reader.GetOrdinal("NetAmount");
                    var cashOrdinal = reader.GetOrdinal("Cash");
                    var creditAmountOrdinal = reader.GetOrdinal("CreditAmount");
                    var paymentStatusOrdinal = reader.GetOrdinal("PaymentStatus");

                    while (await reader.ReadAsync())
                    {
                        list.Add(new SalesListDto
                        {
                            SalesId = Convert.ToInt64(reader.GetValue(salesIdOrdinal)),
                            InvoiceNumber = GetStringOrDefault(reader, invoiceNumberOrdinal),
                            SalesDate = reader.GetDateTime(salesDateOrdinal),
                            CustomerName = GetStringOrDefault(reader, customerNameOrdinal, "Walk-in"),
                            SalesPerson = GetStringOrDefault(reader, salesPersonOrdinal),
                            TotalAmount = GetDecimalOrDefault(reader, totalAmountOrdinal),
                            Discount = GetDecimalOrDefault(reader, discountOrdinal),
                            TaxAmount = GetDecimalOrDefault(reader, taxAmountOrdinal),
                            NetAmount = GetDecimalOrDefault(reader, netAmountOrdinal),
                            Cash = GetDecimalOrDefault(reader, cashOrdinal),
                            CreditAmount = GetDecimalOrDefault(reader, creditAmountOrdinal),
                            PaymentStatus = GetStringOrDefault(reader, paymentStatusOrdinal)
                        });
                    }
                }
            }

            return list;
        }

        public async Task<List<SalesLineItemDto>> GetSalesLineItemsAsync(long salesId)
        {
            var list = new List<SalesLineItemDto>();

            const string sql = @"
SELECT
    COALESCE(
        NULLIF(
            LTRIM(RTRIM(
                CASE
                    WHEN ISNULL(v.[Name], '') <> '' AND ISNULL(mi.[Name], '') <> ''
                        THEN mi.[Name] + ' - ' + v.[Name]
                    ELSE ISNULL(mi.[Name], '')
                END)), ''),
        NULLIF(p.[Name], ''),
        CONCAT('Item #', CAST(sl.[ProductId] AS NVARCHAR(20)))) AS ItemName,
    CAST(sl.[Quantity] AS DECIMAL(18, 3)) AS Quantity,
    CAST(sl.[UnitPrice] AS DECIMAL(18, 2)) AS UnitPrice,
    
    -- ALUTHIN ADD KARAPU COLUMNS 2KA:
    CAST(ISNULL(sl.[DiscountAmount], 0) AS DECIMAL(18, 2)) AS Discount,
    CAST(ISNULL(sl.[TaxAmount], 0) AS DECIMAL(18, 2)) AS TaxAmount,

    CAST(ISNULL(sl.[LineTotal], (sl.[UnitPrice] * sl.[Quantity]) - ISNULL(sl.[DiscountAmount], 0)) AS DECIMAL(18, 2)) AS LineTotal
FROM [Sales].[SalesLine] sl
LEFT JOIN [Restaurant].[Variant] v ON v.[Id] = sl.[ProductId]
LEFT JOIN [Restaurant].[MenuItem] mi ON mi.[Id] = v.[MenuItemId]
LEFT JOIN [Inventory].[Product] p ON p.[Id] = sl.[ProductId]
WHERE sl.[SalesId] = @SalesId
ORDER BY TRY_CAST(v.[ItemCode] AS INT) ASC, v.[ItemCode] ASC, sl.[Id] ASC;";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.CommandType = CommandType.Text;
                command.Parameters.Add("@SalesId", SqlDbType.BigInt).Value = salesId;

                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        list.Add(new SalesLineItemDto
                        {
                            ItemName = GetValue<string>(reader, "ItemName"),
                            Quantity = GetValue<decimal>(reader, "Quantity"),
                            UnitPrice = GetValue<decimal>(reader, "UnitPrice"),
                            LineTotal = GetValue<decimal>(reader, "LineTotal"),

                            Discount = GetValue<decimal>(reader, "Discount"),
                            TaxAmount = GetValue<decimal>(reader, "TaxAmount"),
                        });
                    }
                }
            }

            return list;
        }

        #endregion

        #region Private method
        private void AddMainParameters(SqlCommand command, Sale sale)
        {
            command.Parameters.AddWithValue("@BranchId", sale.BranchId);
            command.Parameters.AddWithValue("@CustomerId", (object)sale.CustomerId ?? DBNull.Value);
            command.Parameters.AddWithValue("@TotalAmount", sale.TotalAmount);
            command.Parameters.AddWithValue("@Discount", sale.Discount);
            command.Parameters.AddWithValue("@CashGiven", sale.CashGiven);
            command.Parameters.AddWithValue("@IsTaxInvoice", sale.IsTaxInvoice);
            command.Parameters.AddWithValue("@TaxInvoiceNumber", (object)sale.TaxInvoiceNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("@CreatedBy", sale.CreatedBy);

            command.Parameters.AddWithValue("@OrderId", (object)sale.OrderId ?? DBNull.Value);
            command.Parameters.AddWithValue("@TaxAmount", sale.TaxAmount);
            command.Parameters.AddWithValue("@ServiceChargeAmount", sale.ServiceChargeAmount);
            command.Parameters.AddWithValue("@ShiftId", (object)sale.ShiftId ?? DBNull.Value);
            // command.Parameters.AddWithValue("@RestaurantOrderId", (object)sale.LinkedOrderId ?? DBNull.Value);
        }

        private void AddHoldSaleParameters(SqlCommand command, HoldSaleRequestDto dto)
        {
            command.Parameters.AddWithValue("@CurrentSalesId", dto.SalesId ?? (object)DBNull.Value);
            command.Parameters.Add("@BranchId", SqlDbType.Int).Value = dto.BranchId;
            command.Parameters.Add("@CustomerId", SqlDbType.Int).Value = (object)dto.CustomerId ?? DBNull.Value;
            command.Parameters.Add("@TotalAmount", SqlDbType.Decimal).Value = dto.TotalAmount;
            command.Parameters.Add("@Discount", SqlDbType.Decimal).Value = dto.Discount;
            command.Parameters.Add("@IsTaxInvoice", SqlDbType.Bit).Value = dto.IsTaxInvoice;
            command.Parameters.Add("@TaxInvoiceNumber", SqlDbType.NVarChar, 50).Value = (object)dto.TaxInvoiceNumber ?? DBNull.Value;
            command.Parameters.Add("@CreatedBy", SqlDbType.Int).Value = dto.CreatedBy;
            command.Parameters.Add("@OrderId", SqlDbType.BigInt).Value = (object)dto.OrderId ?? DBNull.Value;
            command.Parameters.Add("@TaxAmount", SqlDbType.Decimal).Value = dto.TaxAmount;
            command.Parameters.Add("@ServiceChargeAmount", SqlDbType.Decimal).Value = dto.ServiceChargeAmount;
            command.Parameters.Add("@ShiftId", SqlDbType.Int).Value = (object)dto.ShiftId ?? DBNull.Value;
        }

        private void AddPaymentsParameter(SqlCommand command, IEnumerable<PaymentDetail> payments)
        {
            var dataTable = new DataTable();

            var paymentTerminalIdColumn = dataTable.Columns.Add("PaymentTerminalId", typeof(int));
            paymentTerminalIdColumn.AllowDBNull = true;

            var paymentMethodColumn = dataTable.Columns.Add("PaymentMethod", typeof(string));
            paymentMethodColumn.AllowDBNull = false;

            var amountColumn = dataTable.Columns.Add("Amount", typeof(decimal));
            amountColumn.AllowDBNull = false;

            var referenceNumberColumn = dataTable.Columns.Add("ReferenceNumber", typeof(string));
            referenceNumberColumn.AllowDBNull = true;

            foreach (var payment in payments ?? new List<PaymentDetail>())
            {
                dataTable.Rows.Add(
                    (object)payment.PaymentTerminalId ?? DBNull.Value,
                    payment.PaymentMethod,
                    payment.Amount,
                    (object)payment.ReferenceNumber ?? DBNull.Value);
            }

            var param = command.Parameters.AddWithValue("@Payments", dataTable);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = "[Sales].[PaymentListType]";
        }

        private void AddPaymentsParameter(SqlCommand command, IEnumerable<SalePaymentRequestDto> payments)
        {
            var dataTable = CreatePaymentsDataTable();

            foreach (var payment in payments ?? new List<SalePaymentRequestDto>())
            {
                dataTable.Rows.Add(
                    (object)payment.PaymentTerminalId ?? DBNull.Value,
                    payment.PaymentMethod,
                    payment.Amount,
                    (object)payment.ReferenceNumber ?? DBNull.Value);
            }

            var param = command.Parameters.AddWithValue("@Payments", dataTable);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = "[Sales].[PaymentListType]";
        }

        private void AddLineItemsParameter(SqlCommand command, IEnumerable<SalesLine> lines)
        {
            var table = new DataTable();
            // MATCH THIS EXACTLY TO YOUR SQL TYPE [Sales].[SalesLineType]
            table.Columns.Add("ProductId", typeof(int));
            table.Columns.Add("Quantity", typeof(decimal));
            table.Columns.Add("UnitPrice", typeof(decimal));
            table.Columns.Add("DiscountAmount", typeof(decimal));
            table.Columns.Add("TaxAmount", typeof(decimal));

            foreach (var line in lines)
            {
                table.Rows.Add(
                    line.ProductId,       // This is the VariantId
                    line.Quantity,
                    line.UnitPrice,
                    line.LineDiscount,    // Mapped to DiscountAmount
                    line.TaxAmount
                );
            }

            var param = command.Parameters.AddWithValue("@SalesLines", table);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = "[Sales].[SalesLineType]";
        }

        private void AddLineItemsParameter(SqlCommand command, IEnumerable<SaleLineRequestDto> lines)
        {
            var table = CreateSalesLinesDataTable();

            foreach (var line in lines ?? new List<SaleLineRequestDto>())
            {
                table.Rows.Add(
                    line.ProductId,
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountAmount,
                    line.TaxAmount);
            }

            var param = command.Parameters.AddWithValue("@SalesLines", table);
            param.SqlDbType = SqlDbType.Structured;
            param.TypeName = "[Sales].[SalesLineType]";
        }

        private static DataTable CreatePaymentsDataTable()
        {
            var dataTable = new DataTable();

            var paymentTerminalIdColumn = dataTable.Columns.Add("PaymentTerminalId", typeof(int));
            paymentTerminalIdColumn.AllowDBNull = true;

            var paymentMethodColumn = dataTable.Columns.Add("PaymentMethod", typeof(string));
            paymentMethodColumn.AllowDBNull = false;

            var amountColumn = dataTable.Columns.Add("Amount", typeof(decimal));
            amountColumn.AllowDBNull = false;

            var referenceNumberColumn = dataTable.Columns.Add("ReferenceNumber", typeof(string));
            referenceNumberColumn.AllowDBNull = true;

            return dataTable;
        }

        private static DataTable CreateSalesLinesDataTable()
        {
            var table = new DataTable();
            table.Columns.Add("ProductId", typeof(int));
            table.Columns.Add("Quantity", typeof(decimal));
            table.Columns.Add("UnitPrice", typeof(decimal));
            table.Columns.Add("DiscountAmount", typeof(decimal));
            table.Columns.Add("TaxAmount", typeof(decimal));

            return table;
        }
        private void AddOutputParameter(SqlCommand command)
        {
            var outputParam = new SqlParameter("@SalesId", SqlDbType.BigInt)
            {
                Direction = ParameterDirection.Output
            };
            command.Parameters.Add(outputParam);
        }

        private static decimal GetDecimalOrDefault(SqlDataReader reader, int ordinal)
        {
            return reader.IsDBNull(ordinal)
                ? 0m
                : Convert.ToDecimal(reader.GetValue(ordinal));
        }

        private static string GetStringOrDefault(SqlDataReader reader, int ordinal, string defaultValue = "")
        {
            return reader.IsDBNull(ordinal)
                ? defaultValue
                : reader.GetValue(ordinal).ToString();
        }

        private static string NormalizePaymentTypeFilter(string paymentType)
        {
            if (string.IsNullOrWhiteSpace(paymentType))
                return paymentType;

            var normalized = paymentType.Trim().ToUpperInvariant().Replace(" ", "_");
            return normalized == "BANK_TRANSFER" ? "BANK_TRANSFER" : paymentType;
        }

        private static DataTable SortByNumericItemCodeIfAvailable(DataTable table)
        {
            if (table == null || !table.Columns.Contains("ItemCode"))
                return table;

            table.Columns.Add("__ItemCodeSort", typeof(int));

            foreach (DataRow row in table.Rows)
            {
                var rawItemCode = row["ItemCode"] == DBNull.Value ? null : Convert.ToString(row["ItemCode"]);
                row["__ItemCodeSort"] = int.TryParse(rawItemCode, out var itemCode)
                    ? itemCode
                    : int.MaxValue;
            }

            var view = table.DefaultView;
            view.Sort = "__ItemCodeSort ASC, ItemCode ASC";
            var sorted = view.ToTable();
            sorted.Columns.Remove("__ItemCodeSort");

            return sorted;
        }
        #endregion
    }
}
