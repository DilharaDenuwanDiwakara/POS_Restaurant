using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Sales;

namespace PointOfSale.Infrastructure.Repositories.Sales
{
    public class DashboardRepository : BaseRepository, IDashboardRepository
    {
        public DashboardRepository(DatabaseConnection dbConnection) : base(dbConnection) { }

        public async Task<DashboardOverviewDto> GetOverviewAsync(int? branchId, DateTime fromDate, DateTime toDate)
        {
            var result = new DashboardOverviewDto
            {
                FromDate = fromDate.Date,
                ToDate = toDate.Date
            };

            var start = fromDate.Date;
            var endExclusive = toDate.Date.AddDays(1);
            var today = DateTime.Today;

            // Inline SQL — uses [Status] = 'COMPLETED' so no IsHold/IsVoid columns are needed.
            // Each SELECT is separated by a semicolon so ADO.NET receives 8 result sets,
            // matching the original stored-procedure contract exactly.
            const string sql = @"
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;
-- RS1: Overview KPIs
;WITH FS AS (
    SELECT s.*
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @FromDate
      AND  s.[SalesDate] <  @ToDateExclusive
      AND  s.[Status]    =  'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
), TodaySummary AS (
    -- Today's KPIs are independent of the selected reporting period.
    SELECT ISNULL(SUM(s.[SubTotal]), 0) AS TodaySales,
           COUNT(1) AS TodayOrderCount
    FROM [Sales].[Sales] s
    WHERE s.[SalesDate] >= @Today
      AND s.[SalesDate] < @Tomorrow
      AND s.[Status] = 'COMPLETED'
      AND (@BranchId IS NULL OR s.[BranchId] = @BranchId)
)
SELECT
    ISNULL(SUM(fs.[SubTotal]), 0)                                                  AS TotalSales,
    COUNT(1)                                                                        AS OrderCount,
    ISNULL(AVG(CAST(fs.[SubTotal] AS DECIMAL(18,4))), 0)                           AS AverageOrderValue,
    ISNULL(SUM(fs.[DiscountAmount]), 0)                                             AS TotalDiscount,
    CASE WHEN ISNULL(SUM(fs.[SubTotal]), 0) = 0 THEN 0
         ELSE (SUM(fs.[DiscountAmount]) / NULLIF(SUM(fs.[SubTotal]), 0)) * 100 END  AS DiscountRatePercent,
    AVG(CASE WHEN o.[Id] IS NOT NULL
             THEN DATEDIFF(MINUTE, o.[OrderDate], fs.[SalesDate]) END)              AS AverageTableTurnMinutes,
    (SELECT TodaySales FROM TodaySummary)                                            AS TodaySales,
    (SELECT TodayOrderCount FROM TodaySummary)                                       AS TodayOrderCount,
    ISNULL((SUM(fs.[SubTotal]) / NULLIF(SUM(o.[GuestCount]), 0)), 0)              AS AveragePerHead
FROM FS fs
LEFT JOIN [Restaurant].[Order] o ON o.[Id] = fs.[OrderId];

-- RS2: Payment method breakdown
;WITH FS AS (
    SELECT s.[Id]
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @FromDate
      AND  s.[SalesDate] <  @ToDateExclusive
      AND  s.[Status]    =  'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
)
SELECT
    ISNULL(SUM(CASE WHEN LOWER(p.[PaymentMethod]) LIKE 'cash%'   THEN p.[Amount] ELSE 0 END), 0) AS CashSales,
    ISNULL(SUM(CASE WHEN LOWER(p.[PaymentMethod]) LIKE 'bank%'
                      OR LOWER(p.[PaymentMethod]) LIKE '%transfer%' THEN p.[Amount] ELSE 0 END), 0) AS BankTransferSales,
    ISNULL(SUM(CASE WHEN LOWER(p.[PaymentMethod]) LIKE 'card%'   THEN p.[Amount] ELSE 0 END), 0) AS CardSales,
    ISNULL(SUM(CASE WHEN LOWER(p.[PaymentMethod]) LIKE 'credit%' THEN p.[Amount] ELSE 0 END), 0) AS CreditSales,
    ISNULL(SUM(CASE WHEN LOWER(p.[PaymentMethod]) NOT LIKE 'cash%'
                     AND LOWER(p.[PaymentMethod]) NOT LIKE 'card%'
                     AND LOWER(p.[PaymentMethod]) NOT LIKE 'credit%'
                     AND LOWER(p.[PaymentMethod]) NOT LIKE 'bank%'
                     AND LOWER(p.[PaymentMethod]) NOT LIKE '%transfer%'
                    THEN p.[Amount] ELSE 0 END), 0)                                               AS OtherSales
FROM [Sales].[Payment] p
INNER JOIN FS ON FS.[Id] = p.[SalesId];

-- RS3: Daily sales (one row per calendar day in the range)
;WITH Days AS (
    SELECT CAST(@FromDate AS DATE) AS DayDate
    UNION ALL
    SELECT DATEADD(DAY, 1, DayDate) FROM Days WHERE DayDate < CAST(@ToDate AS DATE)
),
SPD AS (
    SELECT CAST(s.[SalesDate] AS DATE) AS DayDate,
           ISNULL(SUM(s.[SubTotal]), 0) AS SalesAmount,
           COUNT(1)                      AS OrderCount
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @FromDate
      AND  s.[SalesDate] <  @ToDateExclusive
      AND  s.[Status]    =  'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
    GROUP BY CAST(s.[SalesDate] AS DATE)
)
SELECT d.DayDate,
       ISNULL(spd.SalesAmount, 0) AS SalesAmount,
       ISNULL(spd.OrderCount,  0) AS OrderCount
FROM Days d
LEFT JOIN SPD spd ON spd.DayDate = d.DayDate
ORDER BY d.DayDate
OPTION (MAXRECURSION 370);

-- RS4: Top 5 items by quantity
;WITH FS AS (
    SELECT s.[Id]
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @FromDate
      AND  s.[SalesDate] <  @ToDateExclusive
      AND  s.[Status]    =  'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
)
SELECT TOP (5)
    sl.[ProductId],
    COALESCE(NULLIF(mi.[Name],''), NULLIF(p.[Name],''),
             CONCAT('Item #', CAST(sl.[ProductId] AS NVARCHAR(20))))                          AS ItemName,
    CAST(SUM(sl.[Quantity]) AS DECIMAL(18,3))                                                 AS Quantity,
    CAST(SUM(ISNULL(sl.[LineTotal],
         (sl.[UnitPrice]*sl.[Quantity])-sl.[DiscountAmount])) AS DECIMAL(18,2))               AS Revenue,
    -- All items in the period (window runs before TOP), for percentage shares.
    CAST(SUM(SUM(sl.[Quantity])) OVER() AS DECIMAL(18,3))                                     AS TotalQuantity
FROM [Sales].[SalesLine] sl
INNER JOIN FS ON FS.[Id] = sl.[SalesId]
LEFT JOIN [Restaurant].[Variant]  v  ON v.[Id]  = sl.[ProductId]
LEFT JOIN [Restaurant].[MenuItem] mi ON mi.[Id] = v.[MenuItemId]
LEFT JOIN [Inventory].[Product]   p  ON p.[Id]  = sl.[ProductId]
GROUP BY sl.[ProductId],
         COALESCE(NULLIF(mi.[Name],''), NULLIF(p.[Name],''),
                  CONCAT('Item #', CAST(sl.[ProductId] AS NVARCHAR(20))))
ORDER BY SUM(sl.[Quantity]) DESC,
         SUM(ISNULL(sl.[LineTotal],(sl.[UnitPrice]*sl.[Quantity])-sl.[DiscountAmount])) DESC;

-- RS5: Hourly sales for today
;WITH Hours AS (
    SELECT 0 AS HourOfDay
    UNION ALL
    SELECT HourOfDay + 1 FROM Hours WHERE HourOfDay < 23
),
SPH AS (
    SELECT DATEPART(HOUR, s.[SalesDate])  AS HourOfDay,
           ISNULL(SUM(s.[SubTotal]), 0)  AS SalesAmount,
           COUNT(1)                       AS OrderCount
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @Today
      AND  s.[SalesDate] < @Tomorrow
      AND  s.[Status] = 'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
    GROUP BY DATEPART(HOUR, s.[SalesDate])
)
SELECT h.HourOfDay,
       ISNULL(sph.SalesAmount, 0) AS SalesAmount,
       ISNULL(sph.OrderCount,  0) AS OrderCount
FROM Hours h
LEFT JOIN SPH sph ON sph.HourOfDay = h.HourOfDay
ORDER BY h.HourOfDay
OPTION (MAXRECURSION 24);

-- RS6: Top 5 categories by revenue
;WITH FS AS (
    SELECT s.[Id]
    FROM   [Sales].[Sales] s
    WHERE  s.[SalesDate] >= @FromDate
      AND  s.[SalesDate] <  @ToDateExclusive
      AND  s.[Status]    =  'COMPLETED'
      AND  (@BranchId IS NULL OR s.[BranchId] = @BranchId)
)
SELECT TOP (5)
    COALESCE(NULLIF(mc.[Name],''), 'Uncategorized')                                           AS CategoryName,
    CAST(SUM(ISNULL(sl.[LineTotal],
         (sl.[UnitPrice]*sl.[Quantity])-sl.[DiscountAmount])) AS DECIMAL(18,2))               AS SalesAmount,
    CAST(SUM(sl.[Quantity]) AS DECIMAL(18,3))                                                 AS Quantity,
    -- All categories in the period (window runs before TOP), for percentage shares.
    CAST(SUM(SUM(ISNULL(sl.[LineTotal],
         (sl.[UnitPrice]*sl.[Quantity])-sl.[DiscountAmount]))) OVER() AS DECIMAL(18,2))       AS TotalSalesAmount
FROM [Sales].[SalesLine] sl
INNER JOIN FS ON FS.[Id] = sl.[SalesId]
LEFT JOIN [Restaurant].[Variant]      v  ON v.[Id]  = sl.[ProductId]
LEFT JOIN [Restaurant].[MenuItem]     mi ON mi.[Id] = v.[MenuItemId]
LEFT JOIN [Restaurant].[MenuCategory] mc ON mc.[Id] = mi.[MenuCategoryId]
GROUP BY COALESCE(NULLIF(mc.[Name],''), 'Uncategorized')
ORDER BY SUM(ISNULL(sl.[LineTotal],(sl.[UnitPrice]*sl.[Quantity])-sl.[DiscountAmount])) DESC;

-- RS7: Inventory summary
;WITH StockByProduct AS (
    SELECT ls.ProductId, SUM(ls.AvailableQuantity) AS Qty
    FROM   [Inventory].[LocationStock] ls
    INNER JOIN [Inventory].[Location] l ON l.Id = ls.LocationId
    WHERE  (@BranchId IS NULL OR l.BranchId = @BranchId)
    GROUP BY ls.ProductId
),
ExpiryByProduct AS (
    SELECT pb.ProductId,
           SUM(CASE WHEN pb.ExpiryDate IS NOT NULL AND pb.ExpiryDate < CAST(GETDATE() AS DATE)
                     AND ls.AvailableQuantity > 0 THEN ls.AvailableQuantity ELSE 0 END)      AS ExpiredQty,
           SUM(CASE WHEN pb.ExpiryDate IS NOT NULL AND pb.ExpiryDate >= CAST(GETDATE() AS DATE)
                     AND pb.ExpiryDate <= DATEADD(DAY,7,CAST(GETDATE() AS DATE))
                     AND ls.AvailableQuantity > 0 THEN ls.AvailableQuantity ELSE 0 END)      AS Expiring7Qty
    FROM [Inventory].[ProductBatch]        pb
    INNER JOIN [Inventory].[LocationStock] ls ON ls.BatchId = pb.Id
    INNER JOIN [Inventory].[Location]      l  ON l.Id       = ls.LocationId
    INNER JOIN [Inventory].[Product]       p  ON p.Id       = pb.ProductId
    WHERE (@BranchId IS NULL OR l.BranchId = @BranchId)
      AND p.TrackExpiry = 1
    GROUP BY pb.ProductId
)
SELECT
    SUM(CASE WHEN ISNULL(sbp.Qty,0) <= 0                                    THEN 1 ELSE 0 END) AS OutOfStockItemCount,
    SUM(CASE WHEN ISNULL(sbp.Qty,0) > 0
              AND ISNULL(sbp.Qty,0) <= ISNULL(p.ReorderPoint,0)             THEN 1 ELSE 0 END) AS LowStockItemCount,
    SUM(CASE WHEN ISNULL(ebp.Expiring7Qty,0) > 0                            THEN 1 ELSE 0 END) AS Expiring7DaysCount,
    SUM(CASE WHEN ISNULL(ebp.ExpiredQty,  0) > 0                            THEN 1 ELSE 0 END) AS ExpiredItemCount
FROM [Inventory].[Product] p
LEFT JOIN StockByProduct  sbp ON sbp.ProductId = p.Id
LEFT JOIN ExpiryByProduct ebp ON ebp.ProductId = p.Id
WHERE p.IsActive = 1;

-- RS8: Alerts
;WITH StockByProduct AS (
    SELECT ls.ProductId, SUM(ls.AvailableQuantity) AS Qty
    FROM   [Inventory].[LocationStock] ls
    INNER JOIN [Inventory].[Location] l ON l.Id = ls.LocationId
    WHERE  (@BranchId IS NULL OR l.BranchId = @BranchId)
    GROUP BY ls.ProductId
),
ExpiryAlert AS (
    SELECT TOP (4)
        'EXPIRY' AS AlertType,
        CASE WHEN pb.ExpiryDate < CAST(GETDATE() AS DATE)                   THEN 'HIGH'
             WHEN pb.ExpiryDate <= DATEADD(DAY,3,CAST(GETDATE() AS DATE))   THEN 'MEDIUM'
             ELSE 'LOW' END                                                                   AS Severity,
        p.Name                                                                                AS ItemName,
        CASE WHEN pb.ExpiryDate < CAST(GETDATE() AS DATE)
             THEN CONCAT('Expired on ', CONVERT(VARCHAR(10),pb.ExpiryDate,120))
             ELSE CONCAT('Expires on ', CONVERT(VARCHAR(10),pb.ExpiryDate,120)) END           AS Message,
        CASE WHEN pb.ExpiryDate < CAST(GETDATE() AS DATE)                   THEN 1
             WHEN pb.ExpiryDate <= DATEADD(DAY,3,CAST(GETDATE() AS DATE))   THEN 2
             ELSE 3 END                                                                       AS SeverityRank,
        pb.ExpiryDate AS SortDate
    FROM [Inventory].[ProductBatch]        pb
    INNER JOIN [Inventory].[LocationStock] ls ON ls.BatchId = pb.Id
    INNER JOIN [Inventory].[Location]      l  ON l.Id       = ls.LocationId
    INNER JOIN [Inventory].[Product]       p  ON p.Id       = pb.ProductId
    WHERE pb.ExpiryDate IS NOT NULL
      AND pb.ExpiryDate <= DATEADD(DAY,7,CAST(GETDATE() AS DATE))
      AND ls.AvailableQuantity > 0
      AND p.TrackExpiry = 1
      AND (@BranchId IS NULL OR l.BranchId = @BranchId)
    ORDER BY pb.ExpiryDate ASC
),
LowStockAlert AS (
    SELECT TOP (4)
        'STOCK' AS AlertType,
        CASE WHEN ISNULL(sbp.Qty,0) <= 0 THEN 'HIGH' ELSE 'MEDIUM' END                      AS Severity,
        p.Name                                                                                AS ItemName,
        CASE WHEN ISNULL(sbp.Qty,0) <= 0 THEN 'Out of stock'
             ELSE CONCAT('Low stock: ',CAST(CAST(sbp.Qty AS DECIMAL(18,2)) AS NVARCHAR(30)),
                         ' (Reorder ',CAST(p.ReorderPoint AS NVARCHAR(30)),')') END           AS Message,
        CASE WHEN ISNULL(sbp.Qty,0) <= 0 THEN 1 ELSE 2 END                                  AS SeverityRank,
        CAST(GETDATE() AS DATE)                                                               AS SortDate
    FROM [Inventory].[Product] p
    LEFT JOIN StockByProduct sbp ON sbp.ProductId = p.Id
    WHERE p.IsActive = 1
      AND (ISNULL(sbp.Qty,0) <= 0
           OR (ISNULL(sbp.Qty,0) > 0 AND ISNULL(sbp.Qty,0) <= ISNULL(p.ReorderPoint,0)))
    ORDER BY CASE WHEN ISNULL(sbp.Qty,0) <= 0 THEN 0 ELSE 1 END, ISNULL(sbp.Qty,0) ASC
),
Alerts AS (
    SELECT AlertType,Severity,ItemName,Message,SeverityRank,SortDate FROM ExpiryAlert
    UNION ALL
    SELECT AlertType,Severity,ItemName,Message,SeverityRank,SortDate FROM LowStockAlert
)
SELECT TOP (10) AlertType, Severity, ItemName, Message
FROM Alerts
ORDER BY SeverityRank ASC, SortDate ASC, ItemName ASC;
";

            using (var connection = GetConnection())
            using (var command = new SqlCommand(sql, connection))
            {
                command.CommandType = CommandType.Text;
                command.CommandTimeout = 60;

                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = (object)branchId ?? DBNull.Value;
                command.Parameters.Add("@FromDate", SqlDbType.DateTime2).Value = start;
                command.Parameters.Add("@ToDate", SqlDbType.DateTime2).Value = toDate.Date;
                command.Parameters.Add("@ToDateExclusive", SqlDbType.DateTime2).Value = endExclusive;
                command.Parameters.Add("@Today", SqlDbType.DateTime2).Value = today;
                command.Parameters.Add("@Tomorrow", SqlDbType.DateTime2).Value = today.AddDays(1);

                await connection.OpenAsync();

                using (var reader = await command.ExecuteReaderAsync())
                {
                    // RS1: Overview KPIs
                    if (await reader.ReadAsync())
                    {
                        result.TotalSales = GetValue<decimal>(reader, "TotalSales");
                        result.OrderCount = GetValue<int>(reader, "OrderCount");
                        result.AverageOrderValue = GetValue<decimal>(reader, "AverageOrderValue");
                        result.AveragePerHead = GetValue<decimal>(reader, "AveragePerHead");
                        result.TotalDiscount = GetValue<decimal>(reader, "TotalDiscount");
                        result.DiscountRatePercent = GetValue<decimal>(reader, "DiscountRatePercent");
                        result.TodaySales = GetValue<decimal>(reader, "TodaySales");
                        result.TodayOrderCount = GetValue<int>(reader, "TodayOrderCount");

                        if (!reader.IsDBNull(reader.GetOrdinal("AverageTableTurnMinutes")))
                            result.AverageTableTurnMinutes = Convert.ToDouble(reader["AverageTableTurnMinutes"]);
                    }

                    // RS2: Payment breakdown
                    if (await reader.NextResultAsync() && await reader.ReadAsync())
                    {
                        result.CashSales = GetValue<decimal>(reader, "CashSales");
                        result.BankTransferSales = GetValue<decimal>(reader, "BankTransferSales");
                        result.CardSales = GetValue<decimal>(reader, "CardSales");
                        result.CreditSales = GetValue<decimal>(reader, "CreditSales");
                        result.OtherSales = GetValue<decimal>(reader, "OtherSales");
                    }

                    // RS3: Daily sales
                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.DailySales.Add(new DashboardDailySalesPointDto
                            {
                                Day = GetValue<DateTime>(reader, "DayDate"),
                                SalesAmount = GetValue<decimal>(reader, "SalesAmount"),
                                OrderCount = GetValue<int>(reader, "OrderCount")
                            });
                        }
                    }

                    // RS4: Top items
                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.TopItems.Add(new DashboardTopItemDto
                            {
                                ProductId = GetValue<int>(reader, "ProductId"),
                                Name = GetValue<string>(reader, "ItemName"),
                                Quantity = GetValue<decimal>(reader, "Quantity"),
                                Revenue = GetValue<decimal>(reader, "Revenue")
                            });
                            result.TotalItemQuantity = GetValue<decimal>(reader, "TotalQuantity");
                        }
                    }

                    // RS5: Hourly sales
                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.HourlySalesToday.Add(new DashboardHourlySalesPointDto
                            {
                                HourOfDay = GetValue<int>(reader, "HourOfDay"),
                                SalesAmount = GetValue<decimal>(reader, "SalesAmount"),
                                OrderCount = GetValue<int>(reader, "OrderCount")
                            });
                        }
                    }

                    // RS6: Category sales
                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.CategorySales.Add(new DashboardCategorySalesDto
                            {
                                CategoryName = GetValue<string>(reader, "CategoryName"),
                                SalesAmount = GetValue<decimal>(reader, "SalesAmount"),
                                Quantity = GetValue<decimal>(reader, "Quantity")
                            });
                            result.TotalCategorySales = GetValue<decimal>(reader, "TotalSalesAmount");
                        }
                    }

                    // RS7: Inventory summary
                    if (await reader.NextResultAsync() && await reader.ReadAsync())
                    {
                        result.OutOfStockItemCount = GetValue<int>(reader, "OutOfStockItemCount");
                        result.LowStockItemCount = GetValue<int>(reader, "LowStockItemCount");
                        result.Expiring7DaysCount = GetValue<int>(reader, "Expiring7DaysCount");
                        result.ExpiredItemCount = GetValue<int>(reader, "ExpiredItemCount");
                    }

                    // RS8: Alerts
                    if (await reader.NextResultAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.Alerts.Add(new DashboardAlertDto
                            {
                                AlertType = GetValue<string>(reader, "AlertType"),
                                Severity = GetValue<string>(reader, "Severity"),
                                ItemName = GetValue<string>(reader, "ItemName"),
                                Message = GetValue<string>(reader, "Message")
                            });
                        }
                    }
                }
            }

            await ApplyReconciledTotalsAsync(result, branchId, start, toDate.Date, today);

            return result;
        }

        /// <summary>
        /// Overlays the return-adjusted totals produced by the Sales Summary SP (the same source as
        /// Reports -> Sales Reports) so the dashboard cannot disagree with the report. A failure here
        /// leaves the gross dashboard figures intact.
        /// </summary>
        private async Task ApplyReconciledTotalsAsync(DashboardOverviewDto result, int? branchId, DateTime from, DateTime to, DateTime today)
        {
            try
            {
                var period = await LoadSalesSummaryAsync(branchId, from, to);
                var todayTable = from == today && to == today
                    ? period
                    : await LoadSalesSummaryAsync(branchId, today, today);

                var p = Summarize(period);
                var t = Summarize(todayTable);

                result.HasReconciledTotals = true;
                result.ReturnsTotal = p.Returns;
                result.NetSalesInclVat = p.NetInclVat;
                result.NetSalesExVat = p.NetExVat;
                result.TodayReturnsTotal = t.Returns;
                result.TodayNetSalesInclVat = t.NetInclVat;
                result.TodayNetSalesExVat = t.NetExVat;

                // Payment Mix: net tenders (returns deducted), BANK_TRANSFER separate, remainder in Other.
                result.CashSales = p.Cash;
                result.CardSales = p.Card;
                result.BankTransferSales = p.Bank;
                result.CreditSales = p.Credit;
                result.OtherSales = Math.Max(0m, p.NetInclVat - (p.Cash + p.Card + p.Bank + p.Credit));
            }
            catch (Exception ex) when (ex is SqlException || ex is InvalidOperationException)
            {
                Trace.TraceWarning($"Dashboard reconciled totals unavailable, showing gross figures only: {ex.Message}");
                result.HasReconciledTotals = false;
            }
        }

        private async Task<DataTable> LoadSalesSummaryAsync(int? branchId, DateTime from, DateTime to)
        {
            var table = new DataTable();

            using (var connection = GetConnection())
            using (var command = CreateCommand(connection, "[Sales].[uspGetSalesSummaryReport]"))
            {
                command.CommandTimeout = 120;
                command.Parameters.Add("@BranchId", SqlDbType.Int).Value = (object)branchId ?? DBNull.Value;
                command.Parameters.Add("@StartDate", SqlDbType.DateTime).Value = from.Date;
                command.Parameters.Add("@EndDate", SqlDbType.DateTime).Value = to.Date.AddDays(1).AddTicks(-1);
                command.Parameters.Add("@UserId", SqlDbType.Int).Value = DBNull.Value;

                await connection.OpenAsync();
                using (var reader = await command.ExecuteReaderAsync())
                    table.Load(reader);
            }

            return table;
        }

        private sealed class SummaryTotals
        {
            public decimal Returns, NetInclVat, NetExVat, Cash, Card, Bank, Credit;
        }

        private static SummaryTotals Summarize(DataTable table)
        {
            var totals = new SummaryTotals();
            if (table == null || table.Rows.Count == 0)
                return totals;

            decimal Sum(string column) => table.Columns.Contains(column)
                ? table.Rows.Cast<DataRow>().Sum(r => r[column] == DBNull.Value ? 0m : Convert.ToDecimal(r[column]))
                : 0m;

            decimal First(string column) => table.Columns.Contains(column) && table.Rows[0][column] != DBNull.Value
                ? Convert.ToDecimal(table.Rows[0][column])
                : 0m;

            var gross = Sum("TotalAmount");
            totals.NetInclVat = Sum("NetAmount");
            totals.NetExVat = First("ToDateSalesTotal");

            // CategoryToDateReturnTotal repeats on every item row of a category: take it once per category.
            if (table.Columns.Contains("CategoryToDateReturnTotal") && table.Columns.Contains("ParentCategoryName"))
            {
                totals.Returns = table.Rows.Cast<DataRow>()
                    .GroupBy(r => Convert.ToString(r["ParentCategoryName"]))
                    .Sum(g => g.First()["CategoryToDateReturnTotal"] == DBNull.Value ? 0m : Convert.ToDecimal(g.First()["CategoryToDateReturnTotal"]));
            }
            else
            {
                totals.Returns = gross - totals.NetInclVat;
            }

            totals.Cash = First("PayModeCashTotal");
            totals.Card = First("PayModeCardTotal");
            totals.Bank = First("PayModeBankTransferTotal");
            totals.Credit = First("PayModeCreditTotal");
            return totals;
        }
    }
}
