using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;

namespace PointOfSale.UI.ViewModels.Sales
{
    /// <summary>Compact read-only KPI tile shown in the Sales Reports KPI strip.</summary>
    public sealed class KpiCard
    {
        public KpiCard(string title, string value, string note = null, string tone = null)
        {
            Title = title;
            Value = value;
            Note = note;
            Tone = tone ?? "Neutral";
        }

        public string Title { get; }
        public string Value { get; }
        public string Note { get; }

        /// <summary>Neutral | Good | Warn | Bad</summary>
        public string Tone { get; }
    }

    public sealed class TrendBucket
    {
        public string Label { get; set; }
        public decimal Gross { get; set; }
        public decimal Returns { get; set; }
        public decimal Net { get; set; }
        public DateTime Key { get; set; }
    }

    public sealed class TrendResult
    {
        public bool IsHourly { get; set; }
        public string Title { get; set; }
        public string NetLabel { get; set; }
        public List<TrendBucket> Buckets { get; } = new List<TrendBucket>();
        public bool HasData => Buckets.Any(b => b.Gross != 0m || b.Returns != 0m || b.Net != 0m);
    }

    public sealed class PaymentSlice
    {
        public string Method { get; set; }
        public decimal Amount { get; set; }
    }

    public sealed class SalesTotals
    {
        public decimal Gross { get; set; }
        public decimal Returns { get; set; }
        public decimal Net { get; set; }
        public decimal NetExVat { get; set; }
        public decimal Vat { get; set; }
        public decimal GrossVat { get; set; }
        public decimal WastageAmount { get; set; }
        public decimal? TeaKg { get; set; }
        public bool HasData { get; set; }
    }

    /// <summary>
    /// Pure helpers that shape the raw Sales report DataTables (SP results are not changed) for the
    /// trend chart, payment breakdown, KPI strip and de-duplicated grid. Column names are resolved from
    /// candidate lists because the report SPs are defined in the database, not in this repository.
    /// </summary>
    public static class SalesReportAnalytics
    {
        public static readonly string[] DateColumns = { "InvoiceDate", "SalesDate", "SaleDate", "TransactionDate", "CreatedDate", "CreatedAt", "InvoiceDateTime", "DateTime", "Date", "BusinessDate", "ReportDate" };
        public static readonly string[] InvoiceColumns = { "InvoiceNo", "InvoiceNumber", "InvoiceNum" };
        public static readonly string[] GrossColumns = { "GrossAmount", "GrossTotal", "Gross", "SubTotal", "TotalAmount", "Amount" };
        public static readonly string[] VatColumns = { "VatAmount", "VAT", "TaxAmount", "TotalVat", "TotalTax" };
        public static readonly string[] NetColumns = { "NetAmount", "NetTotal", "Net", "TotalSales", "SalesAmount" };
        public static readonly string[] ItemColumns = { "ItemDescription", "ProductName", "ItemName", "ItemCode", "ProductCode", "Code", "Description", "CategoryName" };
        public static readonly string[] KgColumns = { "TeaWeightKg", "TeaKg", "TotalWeightKg", "WeightKg", "TotalKg", "QuantityKg", "Kg" };

        private static readonly string[] PreferredDetailOrder =
        {
            "InvoiceNo", "InvoiceNumber", "InvoiceDate", "SalesDate", "Date", "CustomerName", "Customer",
            "PayMode", "PaymentMode", "PaymentMethod", "GrossAmount", "VatAmount", "TaxAmount",
            "ReturnAmount", "NetAmount", "IsReturned"
        };

        // Report-level header totals the SPs repeat on every row; shown in the KPI strip instead of the grid.
        private static readonly string[] HeaderTotalFragments =
        {
            "TodaySalesTotal", "ToDateSalesTotal", "LastMonthToDateSalesTotal"
        };

        private static readonly string[] HiddenExactColumns =
        {
            "CompanyName", "CompanyAddress", "CompanyContact", "CompanyContactNumber",
            "ReportTitle", "ReportFromDate", "ReportToDate"
        };

        public static bool IsHiddenGridColumn(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            if (HiddenExactColumns.Any(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase)))
                return true;

            if (name.StartsWith("GrandTotal", StringComparison.OrdinalIgnoreCase))
                return true;

            return HeaderTotalFragments.Any(f => name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ---------- generic helpers ----------

        public static string Find(DataTable table, params string[] candidates)
        {
            if (table == null)
                return null;

            foreach (var candidate in candidates)
            {
                foreach (DataColumn column in table.Columns)
                {
                    if (string.Equals(column.ColumnName, candidate, StringComparison.OrdinalIgnoreCase))
                        return column.ColumnName;
                }
            }

            return null;
        }

        public static decimal Dec(DataRow row, string column)
        {
            if (row == null || column == null || row[column] == DBNull.Value)
                return 0m;

            if (row[column] is decimal d)
                return d;

            return decimal.TryParse(Convert.ToString(row[column], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var v)
                ? v
                : (decimal.TryParse(Convert.ToString(row[column]), NumberStyles.Any, CultureInfo.CurrentCulture, out v) ? v : 0m);
        }

        private static DateTime? Date(DataRow row, string column)
        {
            if (row == null || column == null || row[column] == DBNull.Value)
                return null;

            if (row[column] is DateTime dt)
                return dt;

            return DateTime.TryParse(Convert.ToString(row[column]), CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed)
                ? (DateTime?)parsed
                : null;
        }

        private static bool Flag(DataRow row, string column)
        {
            if (row == null || column == null || row[column] == DBNull.Value)
                return false;

            var value = row[column];
            if (value is bool b) return b;
            var text = Convert.ToString(value);
            return text == "1" || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Rows with identical values across the given columns collapse to one (removes repeated SP rows).</summary>
        private static List<DataRow> DistinctRows(DataTable table, IEnumerable<string> columns)
        {
            var cols = columns.Where(c => c != null).Distinct().ToArray();
            var seen = new HashSet<string>();
            var result = new List<DataRow>();

            if (table == null)
                return result;

            foreach (DataRow row in table.Rows)
            {
                var key = string.Join("\u001f", cols.Select(c => Convert.ToString(row[c], CultureInfo.InvariantCulture)));
                if (seen.Add(key))
                    result.Add(row);
            }

            return result;
        }

        // ---------- grid ----------

        /// <summary>
        /// Builds the grid table: header-total / company columns removed, repeated rows collapsed,
        /// and Sales Detail columns put in a scannable order.
        /// </summary>
        public static DataTable BuildDisplayTable(DataTable source, bool reorderDetail)
        {
            if (source == null)
                return null;

            var visible = source.Columns.Cast<DataColumn>()
                .Select(c => c.ColumnName)
                .Where(n => !IsHiddenGridColumn(n))
                .ToArray();

            if (visible.Length == 0)
                return source.Copy();

            var view = new DataView(source);
            var table = view.ToTable(true, visible);

            if (reorderDetail)
            {
                var ordinal = 0;
                foreach (var preferred in PreferredDetailOrder)
                {
                    var name = Find(table, preferred);
                    if (name != null && table.Columns[name].Ordinal >= ordinal)
                        table.Columns[name].SetOrdinal(ordinal++);
                }
            }

            return table;
        }

        /// <summary>
        /// Sales Summary grid: one row per category (Qty, QtyKg, Gross, Return, VAT, Net) instead of one row per item
        /// carrying repeated report-level totals. Returns null when the SP shape is not recognised.
        /// </summary>
        public static DataTable BuildSummaryBreakdown(DataTable source)
        {
            var grossColumn = Find(source, "TotalAmount");
            var netColumn = Find(source, "NetAmount");
            if (source == null || source.Rows.Count == 0 || grossColumn == null || netColumn == null)
                return null;

            var categoryColumn = Find(source, "ParentCategoryName", "CategoryName", "Category");
            var qtyColumn = Find(source, "TotalQuantity", "Qty", "Quantity");
            var kgColumn = Find(source, "TotalQuantityKg", "QtyKg", "QuantityKg");
            var vatColumn = Find(source, "VatAmount");
            var returnColumn = Find(source, "CategoryToDateReturnTotal", "CategoryReturnTotal");

            var table = new DataTable("SalesSummaryBreakdown");
            table.Columns.Add("Category", typeof(string));
            table.Columns.Add("Items", typeof(int));
            table.Columns.Add("Qty", typeof(decimal));
            table.Columns.Add("QtyKg", typeof(decimal));
            table.Columns.Add("GrossAmount", typeof(decimal));
            table.Columns.Add("ReturnAmount", typeof(decimal));
            table.Columns.Add("VatAmount", typeof(decimal));
            table.Columns.Add("NetAmount", typeof(decimal));

            var groups = source.Rows.Cast<DataRow>()
                .GroupBy(r => categoryColumn == null || string.IsNullOrWhiteSpace(Convert.ToString(r[categoryColumn]))
                    ? "UNCATEGORIZED"
                    : Convert.ToString(r[categoryColumn]).Trim())
                .Select(g => new
                {
                    Name = g.Key,
                    Rows = g.ToList(),
                    Gross = g.Sum(r => Dec(r, grossColumn)),
                    Net = g.Sum(r => Dec(r, netColumn))
                })
                .OrderByDescending(g => g.Gross)
                .ThenBy(g => g.Name);

            foreach (var g in groups)
            {
                // CategoryToDateReturnTotal repeats on every item row of the category, so take it once.
                var returns = returnColumn != null ? Dec(g.Rows[0], returnColumn) : g.Gross - g.Net;

                table.Rows.Add(
                    g.Name,
                    g.Rows.Count,
                    Math.Round(g.Rows.Sum(r => Dec(r, qtyColumn)), 3),
                    Math.Round(g.Rows.Sum(r => Dec(r, kgColumn)), 3),
                    Math.Round(g.Gross, 2),
                    Math.Round(returns, 2),
                    Math.Round(g.Rows.Sum(r => Dec(r, vatColumn)), 2),
                    Math.Round(g.Net, 2));
            }

            return table;
        }

        /// <summary>Records, total amount and a "(Net)" / "(Gross)" label for the left panel and the footer.</summary>
        public static void ResolveRecordMetrics(DataTable display, out int records, out decimal total, out string label)
        {
            records = 0;
            total = 0m;
            label = "Total Amount";

            if (display == null || display.Rows.Count == 0)
                return;

            var invoiceColumn = Find(display, InvoiceColumns);
            records = invoiceColumn == null
                ? display.Rows.Count
                : display.Rows.Cast<DataRow>().Select(r => Convert.ToString(r[invoiceColumn])).Distinct().Count();

            var netColumn = Find(display, NetColumns);
            var grossColumn = Find(display, GrossColumns);
            var amountColumn = netColumn ?? grossColumn ?? Find(display, "Amount");

            if (amountColumn == null)
                return;

            total = display.Rows.Cast<DataRow>().Sum(r => Dec(r, amountColumn));

            if (amountColumn == netColumn)
                label = "Total Amount (Net)";
            else if (amountColumn == grossColumn)
                label = "Total Amount (Gross)";
        }

        /// <summary>
        /// Single pinned-footer line. Summary / Detail show the reconciled totals with explicit VAT basis labels;
        /// other reports fall back to column sums.
        /// </summary>
        public static string BuildFooter(DataTable display, SalesTotals totals, bool useReconciledTotals)
        {
            if (display == null || display.Rows.Count == 0)
                return string.Empty;

            ResolveRecordMetrics(display, out var records, out _, out _);
            var parts = new List<string> { $"{records:N0} records" };

            if (useReconciledTotals && totals != null && totals.HasData)
            {
                parts.Add($"Gross: {totals.Gross:N2}");
                parts.Add($"Returns: {totals.Returns:N2}");
                parts.Add($"Net ex-VAT: {totals.NetExVat:N2}");
                parts.Add($"Net incl. VAT: {totals.Net:N2}");
                return string.Join("   |   ", parts);
            }

            var amount = Find(display, GrossColumns);
            if (amount != null && display.Columns[amount].DataType != typeof(string) && display.Columns[amount].DataType != typeof(DateTime))
                parts.Add($"Total: {display.Rows.Cast<DataRow>().Sum(r => Dec(r, amount)):N2}");

            return string.Join("   |   ", parts);
        }

        // ---------- trend ----------

        public static TrendResult BuildTrend(DataTable detail, DataTable returns, DateTime start, DateTime end)
        {
            var result = new TrendResult
            {
                IsHourly = start.Date == end.Date,
                NetLabel = "Net Sales (incl. VAT)"
            };

            var sales = new List<KeyValuePair<DateTime, decimal>>();
            decimal totalGross = 0m, totalVat = 0m;

            var dateColumn = Find(detail, DateColumns);
            var grossColumn = Find(detail, GrossColumns);
            var vatColumn = Find(detail, VatColumns);

            if (dateColumn != null && grossColumn != null)
            {
                var keyColumns = new[] { Find(detail, InvoiceColumns), dateColumn, grossColumn, vatColumn, Find(detail, ItemColumns) };
                foreach (var row in DistinctRows(detail, keyColumns))
                {
                    var when = Date(row, dateColumn);
                    if (when == null)
                        continue;

                    var gross = Dec(row, grossColumn);
                    sales.Add(new KeyValuePair<DateTime, decimal>(when.Value, gross));
                    totalGross += gross;
                    totalVat += Dec(row, vatColumn);
                }
            }

            var refunds = new List<KeyValuePair<DateTime, decimal>>();
            var returnDateColumn = Find(returns, "ReturnDate");
            if (returnDateColumn != null)
            {
                var numberColumn = Find(returns, "ReturnNumber");
                var headerColumn = Find(returns, "HeaderTotalRefund");
                var lineColumn = Find(returns, "LineRefundAmount");

                IEnumerable<IGrouping<string, DataRow>> groups = numberColumn == null
                    ? returns.Rows.Cast<DataRow>().Select((r, i) => new { r, i }).GroupBy(x => x.i.ToString(), x => x.r)
                    : returns.Rows.Cast<DataRow>().GroupBy(r => Convert.ToString(r[numberColumn]));

                foreach (var group in groups)
                {
                    var first = group.First();
                    var when = Date(first, returnDateColumn);
                    if (when == null)
                        continue;

                    var amount = headerColumn != null ? Dec(first, headerColumn) : group.Sum(r => Dec(r, lineColumn));
                    refunds.Add(new KeyValuePair<DateTime, decimal>(when.Value, amount));
                }
            }

            var hasTime = sales.Concat(refunds).Any(p => p.Key.TimeOfDay != TimeSpan.Zero);
            var byHour = result.IsHourly && hasTime;

            Func<DateTime, DateTime> bucketOf = byHour
                ? (Func<DateTime, DateTime>)(d => new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0))
                : d => d.Date;

            var grossBy = sales.GroupBy(p => bucketOf(p.Key)).ToDictionary(g => g.Key, g => g.Sum(p => p.Value));
            var returnBy = refunds.GroupBy(p => bucketOf(p.Key)).ToDictionary(g => g.Key, g => g.Sum(p => p.Value));

            var vatRatio = totalVat != 0m && totalGross > 0m ? totalVat / totalGross : 0m;
            if (vatColumn != null)
                result.NetLabel = "Net Sales (ex-VAT)";

            var keys = new List<DateTime>();
            if (byHour)
            {
                var all = grossBy.Keys.Concat(returnBy.Keys).ToList();
                if (all.Count > 0)
                {
                    for (var h = all.Min(); h <= all.Max(); h = h.AddHours(1))
                        keys.Add(h);
                }
            }
            else
            {
                var days = Math.Max(0, (end.Date - start.Date).Days);
                if (days > 400)
                    days = 400;
                for (var i = 0; i <= days; i++)
                    keys.Add(start.Date.AddDays(i));
            }

            foreach (var key in keys)
            {
                grossBy.TryGetValue(key, out var gross);
                returnBy.TryGetValue(key, out var ret);
                var net = gross - ret;

                result.Buckets.Add(new TrendBucket
                {
                    Key = key,
                    Label = byHour ? key.ToString("HH:00", CultureInfo.CurrentCulture) : key.ToString("dd MMM", CultureInfo.CurrentCulture),
                    Gross = gross,
                    Returns = ret,
                    Net = vatColumn != null ? net * (1m - vatRatio) : net
                });
            }

            result.Title = result.IsHourly
                ? $"Hourly Sales Trend - {start:dd MMM yyyy}"
                : "Daily Sales Trend";

            return result;
        }

        // ---------- payments ----------

        public static string NormalizeMethod(string raw)
        {
            var text = (raw ?? string.Empty).Trim().ToUpperInvariant();
            if (text.Length == 0) return null;
            if (text.Contains("CARD")) return "CARD";
            if (text.Contains("CASH")) return "CASH";
            if (text.Contains("BANK") || text.Contains("TRANSFER")) return "BANK_TRANSFER";
            if (text.Contains("CREDIT")) return "CREDIT";
            return text.Replace(' ', '_');
        }

        /// <summary>
        /// Net tenders (after return deductions) as CASH / CARD / BANK_TRANSFER / CREDIT.
        /// The Sales Summary SP's PayMode*Total columns are the reconciled source. The Payment Mode report only
        /// carries gross tenders per invoice, so it is a fallback (de-duplicated, CREDIT derived).
        /// </summary>
        public static List<PaymentSlice> BuildPaymentSlices(DataTable summary, DataTable payment, decimal netIncludingVat)
        {
            var cashColumn = Find(summary, "PayModeCashTotal");
            var cardColumn = Find(summary, "PayModeCardTotal");
            var bankColumn = Find(summary, "PayModeBankTransferTotal");
            var creditColumn = Find(summary, "PayModeCreditTotal");

            if (summary != null && summary.Rows.Count > 0 && (cashColumn != null || cardColumn != null || bankColumn != null || creditColumn != null))
            {
                var row = summary.Rows[0];
                return new List<PaymentSlice>
                {
                    new PaymentSlice { Method = "CASH", Amount = Dec(row, cashColumn) },
                    new PaymentSlice { Method = "CARD", Amount = Dec(row, cardColumn) },
                    new PaymentSlice { Method = "BANK_TRANSFER", Amount = Dec(row, bankColumn) },
                    new PaymentSlice { Method = "CREDIT", Amount = Dec(row, creditColumn) }
                };
            }

            var amounts = new Dictionary<string, decimal>
            {
                { "CASH", 0m }, { "CARD", 0m }, { "BANK_TRANSFER", 0m }, { "CREDIT", 0m }
            };
            var creditFound = false;

            var methodColumn = Find(payment, "PaymentMethod", "PaymentMode", "PaymentType", "PayMode", "Mode");
            var amountColumn = Find(payment, "Amount", "TotalAmount", "NetAmount", "PaidAmount", "SalesAmount");

            if (payment != null && methodColumn != null && amountColumn != null)
            {
                var invoiceColumn = Find(payment, InvoiceColumns);
                foreach (var row in DistinctRows(payment, new[] { invoiceColumn, methodColumn, amountColumn }))
                {
                    var key = NormalizeMethod(Convert.ToString(row[methodColumn]));
                    if (key == null)
                        continue;

                    amounts.TryGetValue(key, out var current);
                    amounts[key] = current + Dec(row, amountColumn);
                    if (key == "CREDIT")
                        creditFound = true;
                }
            }

            if (!creditFound && netIncludingVat > 0m)
            {
                var paid = amounts.Where(p => p.Key != "CREDIT").Sum(p => p.Value);
                if (netIncludingVat > paid)
                    amounts["CREDIT"] = netIncludingVat - paid;
            }

            return amounts.Select(p => new PaymentSlice { Method = p.Key, Amount = p.Value }).ToList();
        }

        private static decimal FirstNonZero(DataTable table, params string[] candidates)
        {
            var column = Find(table, candidates);
            if (column == null)
                return 0m;

            foreach (DataRow row in table.Rows)
            {
                var value = Dec(row, column);
                if (value != 0m)
                    return value;
            }

            return 0m;
        }

        // ---------- totals + KPIs ----------

        /// <summary>
        /// Reconciled totals. Source of truth is the Sales Summary SP (one row per item):
        /// Gross = sum(TotalAmount), Net incl. VAT = sum(NetAmount), VAT = sum(VatAmount), Net VAT = sum(NetVatAmount),
        /// Net ex-VAT = ToDateSalesTotal. The Sales Detail GrandTotal* header columns are the fallback
        /// (note GrandTotalNet there is the ex-VAT figure).
        /// </summary>
        public static SalesTotals BuildTotals(DataTable summary, DataTable detail, DataTable returns)
        {
            var totals = new SalesTotals();

            // returns report: wastage impact and fallback return total (one HeaderTotalRefund per ReturnNumber)
            decimal returnSum = 0m;
            var numberColumn = Find(returns, "ReturnNumber");
            var headerColumn = Find(returns, "HeaderTotalRefund");
            var lineColumn = Find(returns, "LineRefundAmount");
            var wastageColumn = Find(returns, "IsWastage");

            if (returns != null && returns.Rows.Count > 0)
            {
                var rows = returns.Rows.Cast<DataRow>().ToList();
                if (numberColumn != null && headerColumn != null)
                    returnSum = rows.GroupBy(r => Convert.ToString(r[numberColumn])).Sum(g => Dec(g.First(), headerColumn));
                else if (lineColumn != null)
                    returnSum = rows.Sum(r => Dec(r, lineColumn));

                if (wastageColumn != null && lineColumn != null)
                    totals.WastageAmount = rows.Where(r => Flag(r, wastageColumn)).Sum(r => Dec(r, lineColumn));
            }

            var grossColumn = Find(summary, "TotalAmount");
            var netColumn = Find(summary, "NetAmount");

            if (summary != null && summary.Rows.Count > 0 && grossColumn != null && netColumn != null)
            {
                var vatColumn = Find(summary, "VatAmount");
                var netVatColumn = Find(summary, "NetVatAmount");
                var rows = summary.Rows.Cast<DataRow>().ToList();

                totals.Gross = rows.Sum(r => Dec(r, grossColumn));
                totals.Net = rows.Sum(r => Dec(r, netColumn));
                totals.GrossVat = vatColumn == null ? 0m : rows.Sum(r => Dec(r, vatColumn));
                totals.Vat = netVatColumn == null ? 0m : rows.Sum(r => Dec(r, netVatColumn));

                // CategoryToDateReturnTotal repeats on every item row of a category: count it once per category.
                var returnColumn = Find(summary, "CategoryToDateReturnTotal", "CategoryReturnTotal");
                var categoryColumn = Find(summary, "ParentCategoryName", "CategoryName");
                totals.Returns = returnColumn == null
                    ? totals.Gross - totals.Net
                    : (categoryColumn == null
                        ? Dec(rows[0], returnColumn)
                        : rows.GroupBy(r => Convert.ToString(r[categoryColumn])).Sum(g => Dec(g.First(), returnColumn)));

                var exVat = FirstValue(summary, "ToDateSalesTotal", "TodaySalesTotal");
                totals.NetExVat = exVat ?? (totals.Net - totals.Vat);
            }
            else
            {
                totals.Gross = FirstValue(detail, "GrandTotalAmount") ?? 0m;
                totals.GrossVat = FirstValue(detail, "GrandTotalVat") ?? 0m;
                totals.Returns = FirstValue(detail, "GrandTotalReturn") ?? returnSum;
                totals.NetExVat = FirstValue(detail, "GrandTotalNet") ?? 0m;
                totals.Net = totals.Gross - totals.Returns;
                totals.Vat = totals.Net - totals.NetExVat;
            }

            // tea weight: net kg sold in TEA categories (all categories when none is named TEA)
            var kgColumn = Find(summary, "NetQuantityKg");
            if (summary != null && kgColumn != null && summary.Rows.Count > 0)
            {
                var categoryColumn = Find(summary, "ParentCategoryName", "CategoryName");
                var all = summary.Rows.Cast<DataRow>().ToList();
                var tea = categoryColumn == null
                    ? all
                    : all.Where(r => Convert.ToString(r[categoryColumn]).IndexOf("TEA", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                totals.TeaKg = (tea.Count > 0 ? tea : all).Sum(r => Dec(r, kgColumn));
            }

            totals.HasData = totals.Gross != 0m || totals.Returns != 0m || totals.Net != 0m;
            return totals;
        }

        private static decimal? FirstValue(DataTable table, params string[] candidates)
        {
            var column = Find(table, candidates);
            if (column == null || table.Rows.Count == 0 || table.Rows[0][column] == DBNull.Value)
                return null;
            return Dec(table.Rows[0], column);
        }

        public static void BuildKpis(
            SalesTotals totals,
            IList<PaymentSlice> slices,
            out KpiCard[] accountant,
            out KpiCard[] manager,
            out string reconciliationText,
            out string reconciliationTone)
        {
            decimal Get(string method) => slices.Where(s => s.Method == method).Sum(s => s.Amount);

            var cash = Get("CASH");
            var credit = Get("CREDIT");
            var tenderSum = slices.Sum(s => s.Amount);
            var variance = totals.Net - tenderSum;

            if (!totals.HasData)
            {
                reconciliationText = "No data";
                reconciliationTone = "Neutral";
            }
            else if (Math.Abs(variance) < 0.005m)
            {
                reconciliationText = "Tied out (0.00)";
                reconciliationTone = "Good";
            }
            else if (Math.Abs(variance) <= 0.05m)
            {
                // per-item rounding in the SP (cents) is not a real variance
                reconciliationText = $"Tied out ({variance:N2} rounding)";
                reconciliationTone = "Good";
            }
            else
            {
                reconciliationText = $"Variance {variance:N2}";
                reconciliationTone = "Bad";
            }

            accountant = new[]
            {
                new KpiCard("Net Sales (ex-VAT)", totals.NetExVat.ToString("N2"), $"Incl. VAT {totals.Net:N2}"),
                new KpiCard("Output VAT (Net)", totals.Vat.ToString("N2"), $"Gross VAT {totals.GrossVat:N2}"),
                new KpiCard("Returns / Credit Notes", totals.Returns.ToString("N2"), "Refund vs AR split n/a"),
                new KpiCard("Expected Cash Drawer", cash.ToString("N2")),
                new KpiCard("Open AR Balance", credit.ToString("N2"), null, credit > 0m ? "Warn" : "Neutral"),
                new KpiCard("Tender Tie-out", reconciliationText, $"Tenders {tenderSum:N2} vs Net {totals.Net:N2}", reconciliationTone)
            };

            var cards = new List<KpiCard>
            {
                new KpiCard("Gross Sales", totals.Gross.ToString("N2")),
                new KpiCard("Return Rate", totals.Gross > 0m ? (totals.Returns / totals.Gross).ToString("P1") : "0.0%", null, totals.Gross > 0m && totals.Returns / totals.Gross > 0.1m ? "Warn" : "Neutral"),
                new KpiCard("Wastage Impact", totals.WastageAmount.ToString("N2"), "Returns flagged IsWastage", totals.WastageAmount > 0m ? "Warn" : "Neutral")
            };

            if (totals.TeaKg.HasValue)
                cards.Add(new KpiCard("Tea Weight Sold", totals.TeaKg.Value.ToString("N3") + " Kg"));

            manager = cards.ToArray();
        }
    }
}
