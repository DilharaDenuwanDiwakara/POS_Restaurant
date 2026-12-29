using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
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

            TopItems = new ObservableCollection<TopItemDto>();
            WeeklySales = new ObservableCollection<ChartBar>();
            HourlySales = new ObservableCollection<ChartBar>();
            CategorySales = new ObservableCollection<CategoryChartDto>();
            PaymentBreakdown = new ObservableCollection<PaymentMetricDto>();
            Alerts = new ObservableCollection<DashboardAlertUiDto>();

            RefreshCommand = new AsyncRelayCommand(LoadDashboardAsync);
            _ = LoadDashboardAsync(null);
        }

        public ObservableCollection<string> PeriodOptions { get; }
        public ObservableCollection<TopItemDto> TopItems { get; }
        public ObservableCollection<ChartBar> WeeklySales { get; }
        public ObservableCollection<ChartBar> HourlySales { get; }
        public ObservableCollection<CategoryChartDto> CategorySales { get; }
        public ObservableCollection<PaymentMetricDto> PaymentBreakdown { get; }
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

        private decimal _totalSales;
        public decimal TotalSales
        {
            get => _totalSales;
            set => SetProperty(ref _totalSales, value);
        }

        // ----- Return-adjusted (net) view, reconciled with Reports -> Sales Reports -----
        private bool _hasNetTotals;
        public bool HasNetTotals
        {
            get => _hasNetTotals;
            set => SetProperty(ref _hasNetTotals, value);
        }

        private decimal _returnsTotal;
        public decimal ReturnsTotal
        {
            get => _returnsTotal;
            set => SetProperty(ref _returnsTotal, value);
        }

        private decimal _netSalesInclVat;
        public decimal NetSalesInclVat
        {
            get => _netSalesInclVat;
            set => SetProperty(ref _netSalesInclVat, value);
        }

        private decimal _netSalesExVat;
        public decimal NetSalesExVat
        {
            get => _netSalesExVat;
            set => SetProperty(ref _netSalesExVat, value);
        }

        private string _returnsSubText = string.Empty;
        public string ReturnsSubText
        {
            get => _returnsSubText;
            set => SetProperty(ref _returnsSubText, value);
        }

        private string _netInclSubText = string.Empty;
        public string NetInclSubText
        {
            get => _netInclSubText;
            set => SetProperty(ref _netInclSubText, value);
        }

        private string _netExSubText = string.Empty;
        public string NetExSubText
        {
            get => _netExSubText;
            set => SetProperty(ref _netExSubText, value);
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

        private int _orderCount;
        public int OrderCount
        {
            get => _orderCount;
            set => SetProperty(ref _orderCount, value);
        }

        private decimal _averageOrderValue;
        public decimal AverageOrderValue
        {
            get => _averageOrderValue;
            set => SetProperty(ref _averageOrderValue, value);
        }

        private decimal _averagePerHead;
        public decimal AveragePerHead
        {
            get => _averagePerHead;
            set => SetProperty(ref _averagePerHead, value);
        }

        private decimal _discountRatePercent;
        public decimal DiscountRatePercent
        {
            get => _discountRatePercent;
            set => SetProperty(ref _discountRatePercent, value);
        }

        private string _avgTurnTime = "N/A";
        public string AvgTurnTime
        {
            get => _avgTurnTime;
            set => SetProperty(ref _avgTurnTime, value);
        }

        private decimal _todaySales;
        public decimal TodaySales
        {
            get => _todaySales;
            set => SetProperty(ref _todaySales, value);
        }

        private int _todayOrderCount;
        public int TodayOrderCount
        {
            get => _todayOrderCount;
            set => SetProperty(ref _todayOrderCount, value);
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
            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;

                var (fromDate, toDate) = GetDateRange(SelectedPeriod);

                var rawBranchId = _userSessionService.BranchId;
                var branchId = rawBranchId > 0 ? (int?)rawBranchId : null;

                DateRangeText = $"Loading… BranchId={rawBranchId}, From {fromDate:dd MMM yyyy} to {toDate:dd MMM yyyy}";

                var dashboard = await _dashboardRepository.GetOverviewAsync(branchId, fromDate, toDate);

                TotalSales = dashboard.TotalSales;
                OrderCount = dashboard.OrderCount;
                AverageOrderValue = dashboard.AverageOrderValue;
                AveragePerHead = dashboard.AveragePerHead;
                DiscountRatePercent = dashboard.DiscountRatePercent;
                AvgTurnTime = dashboard.AverageTableTurnMinutes.HasValue
                    ? $"{Math.Round(dashboard.AverageTableTurnMinutes.Value, 0):N0}m"
                    : "N/A";

                HasNetTotals = dashboard.HasReconciledTotals;
                ReturnsTotal = dashboard.ReturnsTotal;
                NetSalesInclVat = dashboard.NetSalesInclVat;
                NetSalesExVat = dashboard.NetSalesExVat;
                ReturnsSubText = $"Today LKR {dashboard.TodayReturnsTotal:N0}";
                NetInclSubText = $"Today LKR {dashboard.TodayNetSalesInclVat:N0}";
                NetExSubText = $"Today LKR {dashboard.TodayNetSalesExVat:N0}";

                TodaySales = dashboard.TodaySales;
                TodayOrderCount = dashboard.TodayOrderCount;
                LowStockItemCount = dashboard.LowStockItemCount;
                OutOfStockItemCount = dashboard.OutOfStockItemCount;
                Expiring7DaysCount = dashboard.Expiring7DaysCount;
                ExpiredItemCount = dashboard.ExpiredItemCount;

                DateRangeText = $"From {fromDate:dd MMM yyyy} to {toDate:dd MMM yyyy}";

                BindWeeklySales(dashboard);
                BindHourlySales(dashboard);
                BindTopItems(dashboard);
                BindCategorySales(dashboard);
                BindPaymentBreakdown(dashboard);
                BindAlerts(dashboard);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Dashboard failed: {ex.Message}";
                System.Windows.MessageBox.Show(
                    $"Dashboard Load Error:\n\n{ex.Message}\n\n--- Stack Trace ---\n{ex.StackTrace}",
                    "Dashboard Diagnostic",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void BindWeeklySales(Core.DTOs.DashboardOverviewDto dashboard)
        {
            WeeklySales.Clear();

            var maxAmount = dashboard.DailySales.Any() ? dashboard.DailySales.Max(x => x.SalesAmount) : 0m;
            var maxAmountSafe = maxAmount <= 0 ? 1 : maxAmount;

            // Scale against a padded axis maximum so the tallest bar never fills the whole plot
            // (a single-day range used to render as a full-height solid block).
            var axisMax = GetPaddedAxisMax(maxAmountSafe);

            foreach (var point in dashboard.DailySales)
            {
                var relative = (double)(point.SalesAmount / maxAmountSafe) * 100d;
                var height = (double)(point.SalesAmount / axisMax) * 100d;
                // One chart hue; stronger days are drawn more solid.
                var barOpacity = relative >= 85 ? 1.0 : relative >= 60 ? 0.75 : 0.5;

                WeeklySales.Add(new ChartBar
                {
                    Label = point.Day.ToString("ddd"),
                    Value = height,
                    Color = "Brush.Chart1",
                    BarOpacity = barOpacity,
                    ToolTipText = $"{point.Day:dd MMM yyyy}: LKR {point.SalesAmount:N0} ({point.OrderCount} orders)"
                });
            }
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
            HourlySales.Clear();

            var activeHours = dashboard.HourlySalesToday.Where(x => x.SalesAmount > 0).ToList();
            var maxAmount = activeHours.Any() ? activeHours.Max(x => x.SalesAmount) : 0m;
            var maxAmountSafe = maxAmount <= 0 ? 1 : maxAmount;

            foreach (var point in dashboard.HourlySalesToday.Where(x => x.HourOfDay >= 8 && x.HourOfDay <= 23))
            {
                var ratio = (double)(point.SalesAmount / maxAmountSafe) * 100d;
                HourlySales.Add(new ChartBar
                {
                    Label = point.HourOfDay.ToString("00"),
                    Value = ratio,
                    Color = "Brush.Chart1",
                    ToolTipText = $"{point.HourOfDay:00}:00 - LKR {point.SalesAmount:N0} ({point.OrderCount} orders)"
                });
            }
        }

        private void BindTopItems(Core.DTOs.DashboardOverviewDto dashboard)
        {
            TopItems.Clear();

            var maxQty = dashboard.TopItems.Any() ? dashboard.TopItems.Max(x => x.Quantity) : 0m;
            var maxQtySafe = maxQty <= 0 ? 1 : maxQty;

            foreach (var item in dashboard.TopItems)
            {
                TopItems.Add(new TopItemDto
                {
                    Name = item.Name,
                    Qty = item.Quantity,
                    Revenue = item.Revenue,
                    Percentage = (int)Math.Round((item.Quantity / maxQtySafe) * 100, 0)
                });
            }
        }

        private void BindCategorySales(Core.DTOs.DashboardOverviewDto dashboard)
        {
            CategorySales.Clear();

            var maxAmount = dashboard.CategorySales.Any() ? dashboard.CategorySales.Max(x => x.SalesAmount) : 0m;
            var maxAmountSafe = maxAmount <= 0 ? 1 : maxAmount;

            foreach (var category in dashboard.CategorySales)
            {
                CategorySales.Add(new CategoryChartDto
                {
                    CategoryName = category.CategoryName,
                    SalesAmount = category.SalesAmount,
                    Quantity = category.Quantity,
                    Percentage = (int)Math.Round((category.SalesAmount / maxAmountSafe) * 100, 0)
                });
            }
        }

        private void BindPaymentBreakdown(Core.DTOs.DashboardOverviewDto dashboard)
        {
            PaymentBreakdown.Clear();

            var total = dashboard.CashSales + dashboard.CardSales + dashboard.BankTransferSales
                        + dashboard.CreditSales + dashboard.OtherSales;
            var divisor = total <= 0 ? 1 : total;

            void Add(string method, decimal amount, string color)
            {
                PaymentBreakdown.Add(new PaymentMetricDto
                {
                    Method = method,
                    Amount = amount,
                    Percentage = (int)Math.Round((amount / divisor) * 100, 0),
                    Color = color
                });
            }

            Add("Cash", dashboard.CashSales, "Brush.Chart1");
            Add("Card", dashboard.CardSales, "Brush.Chart2");
            Add("Bank Transfer", dashboard.BankTransferSales, "Brush.Chart3");
            Add("Credit", dashboard.CreditSales, "Brush.Chart4");

            if (dashboard.OtherSales > 0)
                Add("Other", dashboard.OtherSales, "Brush.DisabledText");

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

    public class TopItemDto
    {
        public string Name { get; set; }
        public decimal Qty { get; set; }
        public decimal Revenue { get; set; }
        public int Percentage { get; set; }
    }

    public class ChartBar
    {
        public string Label { get; set; }
        public double Value { get; set; }
        /// <summary>Theme brush key (for example "Brush.Chart1"); resolved to the active theme by ThemeBrushConverter.</summary>
        public string Color { get; set; }
        public double BarOpacity { get; set; } = 1d;
        public string ToolTipText { get; set; }
    }

    public class PaymentMetricDto
    {
        public string Method { get; set; }
        public decimal Amount { get; set; }
        public int Percentage { get; set; }
        public string Color { get; set; }
    }

    public class CategoryChartDto
    {
        public string CategoryName { get; set; }
        public decimal SalesAmount { get; set; }
        public decimal Quantity { get; set; }
        public int Percentage { get; set; }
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
