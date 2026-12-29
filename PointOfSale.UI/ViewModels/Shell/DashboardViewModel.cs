using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;

namespace PointOfSale.UI.ViewModels.Shell
{
    public class DashboardViewModel : BaseViewModel
    {
        private readonly IDashboardRepository _dashboardRepository;
        private readonly IUserSessionService _userSessionService;

        public DashboardViewModel(IDashboardRepository dashboardRepository, IUserSessionService userSessionService)
        {
            _dashboardRepository = dashboardRepository;
            _userSessionService = userSessionService;

            PeriodOptions = new ObservableCollection<string>
            {
                "Today",
                "Last 7 Days",
                "Last 30 Days",
                "This Month"
            };
            _selectedPeriod = "This Month";

            PrimaryKpis = new ObservableCollection<KpiCard>();
            SecondaryKpis = new ObservableCollection<KpiCard>();
            TopItems = new ObservableCollection<RankRow>();
            SalesTrend = new ObservableCollection<ChartBar>();
            HourlySales = new ObservableCollection<ChartBar>();
            CategorySales = new ObservableCollection<RankRow>();
            PaymentBreakdown = new ObservableCollection<RankRow>();
            Alerts = new ObservableCollection<DashboardAlertUiDto>();

            RefreshCommand = new AsyncRelayCommand(LoadDashboardAsync, _ => !IsBusy);
            _ = LoadDashboardAsync(null);
        }

        public ObservableCollection<string> PeriodOptions { get; }
        public ObservableCollection<KpiCard> PrimaryKpis { get; }
        public ObservableCollection<KpiCard> SecondaryKpis { get; }
        public ObservableCollection<RankRow> TopItems { get; }
        public ObservableCollection<ChartBar> SalesTrend { get; }
        public ObservableCollection<ChartBar> HourlySales { get; }
        public ObservableCollection<RankRow> CategorySales { get; }
        public ObservableCollection<RankRow> PaymentBreakdown { get; }
        public ObservableCollection<DashboardAlertUiDto> Alerts { get; }

        private string _selectedPeriod;
        public string SelectedPeriod
        {
            get => _selectedPeriod;
            set
            {
                if (SetProperty(ref _selectedPeriod, value))
                    _ = LoadDashboardAsync(null);
            }
        }

        private string _dateRangeText = string.Empty;
        public string DateRangeText
        {
            get => _dateRangeText;
            set => SetProperty(ref _dateRangeText, value);
        }

        private string _paymentMixSummary = string.Empty;
        public string PaymentMixSummary
        {
            get => _paymentMixSummary;
            set => SetProperty(ref _paymentMixSummary, value);
        }

        private bool _paymentMixHasVariance;
        public bool PaymentMixHasVariance
        {
            get => _paymentMixHasVariance;
            set => SetProperty(ref _paymentMixHasVariance, value);
        }

        /// <summary>Sales Trend Y-axis labels, top to bottom.</summary>
        private string[] _trendAxis = { "", "", "", "", "" };
        public string[] TrendAxis
        {
            get => _trendAxis;
            private set => SetProperty(ref _trendAxis, value);
        }

        private bool _hasData;
        public bool HasData
        {
            get => _hasData;
            private set => SetProperty(ref _hasData, value);
        }

        private string _lastUpdatedText = string.Empty;
        public string LastUpdatedText
        {
            get => _lastUpdatedText;
            private set => SetProperty(ref _lastUpdatedText, value);
        }

        private bool _isTrendEmpty;
        public bool IsTrendEmpty
        {
            get => _isTrendEmpty;
            private set => SetProperty(ref _isTrendEmpty, value);
        }

        private bool _isHourlyEmpty;
        public bool IsHourlyEmpty
        {
            get => _isHourlyEmpty;
            private set => SetProperty(ref _isHourlyEmpty, value);
        }

        private bool _isPaymentEmpty;
        public bool IsPaymentEmpty
        {
            get => _isPaymentEmpty;
            private set => SetProperty(ref _isPaymentEmpty, value);
        }

        private bool _isCategoryEmpty;
        public bool IsCategoryEmpty
        {
            get => _isCategoryEmpty;
            private set => SetProperty(ref _isCategoryEmpty, value);
        }

        private bool _isTopItemsEmpty;
        public bool IsTopItemsEmpty
        {
            get => _isTopItemsEmpty;
            private set => SetProperty(ref _isTopItemsEmpty, value);
        }

        private bool _isAlertsEmpty;
        public bool IsAlertsEmpty
        {
            get => _isAlertsEmpty;
            private set => SetProperty(ref _isAlertsEmpty, value);
        }

        private int _lowStockItemCount;
        public int LowStockItemCount
        {
            get => _lowStockItemCount;
            set => SetProperty(ref _lowStockItemCount, value);
        }

        private int _outOfStockItemCount;
        public int OutOfStockItemCount
        {
            get => _outOfStockItemCount;
            set => SetProperty(ref _outOfStockItemCount, value);
        }

        private int _expiring7DaysCount;
        public int Expiring7DaysCount
        {
            get => _expiring7DaysCount;
            set => SetProperty(ref _expiring7DaysCount, value);
        }

        private int _expiredItemCount;
        public int ExpiredItemCount
        {
            get => _expiredItemCount;
            set => SetProperty(ref _expiredItemCount, value);
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            set => SetProperty(ref _isBusy, value);
        }

        public ICommand RefreshCommand { get; }

        private async Task LoadDashboardAsync(object obj)
        {
            if (IsBusy)
                return;

            try
            {
                IsBusy = true;
                CommandManager.InvalidateRequerySuggested();
                ErrorMessage = string.Empty;

                var (fromDate, toDate) = GetDateRange(SelectedPeriod);

                var rawBranchId = _userSessionService.BranchId;
                var branchId = rawBranchId > 0 ? (int?)rawBranchId : null;

                var dashboard = await _dashboardRepository.GetOverviewAsync(branchId, fromDate, toDate);

                DateRangeText = $"From {fromDate:dd MMM yyyy} to {toDate:dd MMM yyyy}";
                LowStockItemCount = dashboard.LowStockItemCount;
                OutOfStockItemCount = dashboard.OutOfStockItemCount;
                Expiring7DaysCount = dashboard.Expiring7DaysCount;
                ExpiredItemCount = dashboard.ExpiredItemCount;

                BindKpis(dashboard);
                BindSalesTrend(dashboard);
                BindHourlySales(dashboard);
                BindTopItems(dashboard);
                BindCategorySales(dashboard);
                BindPaymentBreakdown(dashboard);
                BindAlerts(dashboard);

                HasData = true;
                LastUpdatedText = $"Last updated {DateTime.Now:HH:mm}";
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Dashboard load failed: {ex}");
                // Figures from an earlier load stay on screen, so say which period failed.
                ErrorMessage = $"Could not load \"{SelectedPeriod}\": {ex.Message}";
            }
            finally
            {
                IsBusy = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private static string Money(decimal value) => $"LKR {value:N0}";

        /// <summary>Money shortened for the space above a bar, for example 125k.</summary>
        private static string ShortAmount(decimal value)
        {
            if (value >= 1000000m) return $"{value / 1000000m:0.#}M";
            if (value >= 1000m) return $"{value / 1000m:0.#}k";
            return $"{value:N0}";
        }

        private static string Duration(double? minutes)
        {
            if (!minutes.HasValue)
                return "N/A";

            var total = (int)Math.Round(minutes.Value);
            return total >= 60 ? $"{total / 60}h {total % 60}m" : $"{total}m";
        }

        private static string Share(decimal part, decimal total)
        {
            if (total <= 0)
                return "0%";

            var percent = part / total * 100m;
            return percent > 0 && percent < 1 ? "<1%" : $"{percent:0}%";
        }

        private static double Ratio(decimal part, decimal whole)
        {
            return whole <= 0 ? 0d : Math.Max(0d, Math.Min(1d, (double)(part / whole)));
        }

        private void BindKpis(Core.DTOs.DashboardOverviewDto d)
        {
            var net = d.HasReconciledTotals;

            KpiCard NetCard(string title, decimal value, decimal todayValue, string toolTip, bool isDeduction = false) => new KpiCard
            {
                Title = title,
                Value = net ? Money(value) : "—",
                SubText = net ? $"Today {Money(todayValue)}" : "Unavailable",
                ToolTip = toolTip,
                IsAlert = net && (isDeduction ? value != 0 : value < 0)
            };

            KpiCard Card(string title, string value, string subText, string toolTip, bool isAlert = false) => new KpiCard
            {
                Title = title,
                Value = value,
                SubText = subText,
                ToolTip = toolTip,
                IsAlert = isAlert
            };

            PrimaryKpis.Clear();
            PrimaryKpis.Add(NetCard("Net Sales (incl. VAT)", d.NetSalesInclVat, d.TodayNetSalesInclVat,
                "Gross sales less returns, VAT included - matches Sales Reports"));
            PrimaryKpis.Add(Card("Orders", d.OrderCount.ToString("N0"), $"Today {d.TodayOrderCount:N0}",
                "Completed sales in the selected period"));
            PrimaryKpis.Add(Card("Avg Order Value", Money(d.AverageOrderValue), " ",
                "Average invoice subtotal, before bill discounts", d.AverageOrderValue < 0));
            PrimaryKpis.Add(Card("Discounts", Money(d.TotalDiscount), $"{d.DiscountRatePercent:0.#}% of gross sales",
                "Discounts recorded on the bill", d.TotalDiscount != 0));
            PrimaryKpis.Add(NetCard("Returns", d.ReturnsTotal, d.TodayReturnsTotal,
                "Sales returns / credit notes in the selected period", isDeduction: true));

            SecondaryKpis.Clear();
            SecondaryKpis.Add(Card("Gross Sales", Money(d.TotalSales), $"Today {Money(d.TodaySales)}",
                "Invoice subtotals before bill discounts and before sales returns", d.TotalSales < 0));
            SecondaryKpis.Add(NetCard("Net Sales (ex-VAT)", d.NetSalesExVat, d.TodayNetSalesExVat,
                "Net sales excluding output VAT, after returns - matches Sales Reports"));
            SecondaryKpis.Add(Card("Avg Per Head", Money(d.AveragePerHead), " ",
                "Gross sales divided by recorded guests", d.AveragePerHead < 0));
            SecondaryKpis.Add(Card("Avg Table Turn", Duration(d.AverageTableTurnMinutes), " ",
                "Average time from order to bill"));
        }

        private void BindSalesTrend(Core.DTOs.DashboardOverviewDto dashboard)
        {
            var max = dashboard.DailySales.Any() ? dashboard.DailySales.Max(x => x.SalesAmount) : 0m;
            var axisMax = GetPaddedAxisMax(max <= 0 ? 1000m : max);
            TrendAxis = new[] { 4, 3, 2, 1, 0 }.Select(step => Money(axisMax * step / 4m)).ToArray();

            SalesTrend.Clear();
            foreach (var point in dashboard.DailySales)
            {
                var hasSales = point.SalesAmount > 0;
                var amount = hasSales ? $"{Money(point.SalesAmount)} ({point.OrderCount:N0} orders)" : "No sales";

                SalesTrend.Add(new ChartBar
                {
                    Label = point.Day.ToString("dd"),
                    Ratio = Ratio(point.SalesAmount, axisMax),
                    IsEmpty = !hasSales,
                    ToolTipText = $"{point.Day:dd MMM yyyy}, {point.Day:dddd}\n{amount}"
                });
            }

            IsTrendEmpty = max <= 0;
        }

        /// <summary>Axis maximum with ~15% headroom, rounded up to a 1/2/2.5/5 x 10^n step.</summary>
        private static decimal GetPaddedAxisMax(decimal maxValue)
        {
            var padded = (double)maxValue * 1.15d;
            var magnitude = Math.Pow(10, Math.Floor(Math.Log10(padded)));
            foreach (var step in new[] { 1d, 2d, 2.5d, 5d, 10d })
            {
                var candidate = step * magnitude;
                if (candidate >= padded)
                    return (decimal)candidate;
            }

            return (decimal)padded;
        }

        private void BindHourlySales(Core.DTOs.DashboardOverviewDto dashboard)
        {
            var hours = dashboard.HourlySalesToday.Where(x => x.HourOfDay >= 8 && x.HourOfDay <= 23).ToList();
            var max = hours.Any() ? hours.Max(x => x.SalesAmount) : 0m;

            HourlySales.Clear();
            foreach (var point in hours)
            {
                var hasSales = point.SalesAmount > 0;
                HourlySales.Add(new ChartBar
                {
                    Label = point.HourOfDay.ToString("00"),
                    ValueText = hasSales ? ShortAmount(point.SalesAmount) : " ",
                    Ratio = Ratio(point.SalesAmount, max),
                    ToolTipText = hasSales
                        ? $"{point.HourOfDay:00}:00\n{Money(point.SalesAmount)} ({point.OrderCount:N0} orders)"
                        : $"{point.HourOfDay:00}:00\nNo sales"
                });
            }

            IsHourlyEmpty = max <= 0;
        }

        private void BindTopItems(Core.DTOs.DashboardOverviewDto dashboard)
        {
            var max = dashboard.TopItems.Any() ? dashboard.TopItems.Max(x => x.Quantity) : 0m;

            TopItems.Clear();
            foreach (var item in dashboard.TopItems)
            {
                TopItems.Add(new RankRow
                {
                    Name = item.Name,
                    ValueText = Money(item.Revenue),
                    DetailText = $"Qty {item.Quantity:N0}",
                    ShareText = Share(item.Quantity, dashboard.TotalItemQuantity),
                    BarValue = Ratio(item.Quantity, max) * 100d,
                    ColorKey = "Brush.Chart1"
                });
            }

            IsTopItemsEmpty = TopItems.Count == 0;
        }

        private void BindCategorySales(Core.DTOs.DashboardOverviewDto dashboard)
        {
            var max = dashboard.CategorySales.Any() ? dashboard.CategorySales.Max(x => x.SalesAmount) : 0m;

            CategorySales.Clear();
            foreach (var category in dashboard.CategorySales)
            {
                CategorySales.Add(new RankRow
                {
                    Name = category.CategoryName,
                    ValueText = Money(category.SalesAmount),
                    ShareText = Share(category.SalesAmount, dashboard.TotalCategorySales),
                    BarValue = Ratio(category.SalesAmount, max) * 100d,
                    ColorKey = "Brush.Chart1"
                });
            }

            IsCategoryEmpty = CategorySales.Count == 0;
        }

        private void BindPaymentBreakdown(Core.DTOs.DashboardOverviewDto dashboard)
        {
            PaymentBreakdown.Clear();

            var total = dashboard.CashSales + dashboard.CardSales + dashboard.BankTransferSales
                        + dashboard.CreditSales + dashboard.OtherSales;

            void Add(string method, decimal amount, string color)
            {
                PaymentBreakdown.Add(new RankRow
                {
                    Name = method,
                    ValueText = Money(amount),
                    ShareText = Share(amount, total),
                    BarValue = Ratio(amount, total) * 100d,
                    ColorKey = color
                });
            }

            IsPaymentEmpty = total == 0;
            if (!IsPaymentEmpty)
            {
                Add("Cash", dashboard.CashSales, "Brush.Chart1");
                Add("Card", dashboard.CardSales, "Brush.Chart2");
                Add("Bank Transfer", dashboard.BankTransferSales, "Brush.Chart3");
                Add("Credit", dashboard.CreditSales, "Brush.Chart4");

                if (dashboard.OtherSales > 0)
                    Add("Other", dashboard.OtherSales, "Brush.DisabledText");
            }

            if (dashboard.HasReconciledTotals)
            {
                var variance = dashboard.NetSalesInclVat - total;
                PaymentMixHasVariance = Math.Abs(variance) > 0.05m;
                PaymentMixSummary = PaymentMixHasVariance
                    ? $"Tenders LKR {total:N2} vs Net Sales LKR {dashboard.NetSalesInclVat:N2} (variance {variance:N2})"
                    : $"Tenders LKR {total:N2} = Net Sales incl. VAT (return-adjusted)";
            }
            else
            {
                PaymentMixHasVariance = false;
                PaymentMixSummary = $"Tenders LKR {total:N2} (gross payments, not return-adjusted)";
            }
        }

        private void BindAlerts(Core.DTOs.DashboardOverviewDto dashboard)
        {
            Alerts.Clear();

            foreach (var alert in dashboard.Alerts)
            {
                Alerts.Add(new DashboardAlertUiDto
                {
                    AlertType = alert.AlertType,
                    Severity = alert.Severity,
                    ItemName = alert.ItemName,
                    Message = alert.Message,
                    SeverityColor = alert.Severity == "HIGH" ? "#C62828" : alert.Severity == "MEDIUM" ? "#EF6C00" : "#1565C0"
                });
            }

            IsAlertsEmpty = Alerts.Count == 0;
        }

        private (DateTime fromDate, DateTime toDate) GetDateRange(string period)
        {
            var today = DateTime.Today;

            switch (period)
            {
                case "Today":
                    return (today, today);
                case "Last 30 Days":
                    return (today.AddDays(-29), today);
                case "This Month":
                    return (new DateTime(today.Year, today.Month, 1), today);
                case "Last 7 Days":
                default:
                    return (today.AddDays(-6), today);
            }
        }
    }

    public class KpiCard
    {
        public string Title { get; set; }
        public string Value { get; set; }
        public string SubText { get; set; }
        public string ToolTip { get; set; }
        /// <summary>True for a non-zero deduction or a negative figure; drawn in red.</summary>
        public bool IsAlert { get; set; }
    }

    public class ChartBar
    {
        public string Label { get; set; }
        public string ValueText { get; set; }
        /// <summary>Bar height as a share of the plot, 0..1.</summary>
        public double Ratio { get; set; }
        public bool IsEmpty { get; set; }
        public string ToolTipText { get; set; }
        public GridLength BarHeight => new GridLength(Ratio, GridUnitType.Star);
        public GridLength SpaceHeight => new GridLength(1d - Ratio, GridUnitType.Star);
    }

    public class RankRow
    {
        public string Name { get; set; }
        public string ValueText { get; set; }
        public string DetailText { get; set; }
        public string ShareText { get; set; }
        public double BarValue { get; set; }
        /// <summary>Theme brush key (for example "Brush.Chart1"); resolved by ThemeBrushConverter.</summary>
        public string ColorKey { get; set; }
    }

    public class DashboardAlertUiDto
    {
        public string AlertType { get; set; }
        public string Severity { get; set; }
        public string ItemName { get; set; }
        public string Message { get; set; }
        public string SeverityColor { get; set; }
    }
}
