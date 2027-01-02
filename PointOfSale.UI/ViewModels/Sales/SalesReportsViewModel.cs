using System;
using System.Collections.ObjectModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Win32;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.System;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Security;
using PointOfSale.Core.Models.System;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Services;
using SkiaSharp;

namespace PointOfSale.UI.ViewModels.Sales
{
    public class SalesReportsViewModel : BaseViewModel
    {
        private readonly ISalesReportService _salesReportService;
        private readonly IBranchRepository _branchRepository;
        private readonly IReportService _reportService;
        private readonly IExcelService _excelService;
        private readonly IUserSessionService _userSessionService;
        private readonly AsyncRelayCommand _generateReportCommand;
        private readonly AsyncRelayCommand _printReportCommand;
        private readonly AsyncRelayCommand _exportCommand;
        private readonly IThemeService _themeService;
        private TrendResult _lastTrend;
        private System.Collections.Generic.IList<PaymentSlice> _lastPaymentSlices;
        private DataTable _lastPaymentReport;
        private DataTable _rawReport;

        public SalesReportsViewModel(
            ISalesReportService salesReportService,
            IBranchRepository branchRepository,
            IReportService reportService,
            IExcelService excelService,
            IUserSessionService userSessionService,
            IThemeService themeService)
        {
            _themeService = themeService;
            // Weak subscription: this view model is transient and must not be kept alive by the singleton service.
            WeakEventManager<IThemeService, EventArgs>.AddHandler(_themeService, nameof(IThemeService.ThemeChanged), OnThemeChanged);
            _salesReportService = salesReportService;
            _branchRepository = branchRepository;
            _reportService = reportService;
            _excelService = excelService;
            _userSessionService = userSessionService;

            foreach (var reportType in _salesReportService.GetAvailableReportTypes().Where(r => CanRun(r.Key)))
                ReportTypes.Add(reportType);

            SelectedReportType = ReportTypes.FirstOrDefault();
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            ReportTitle = "Sales Reports";

            _generateReportCommand = new AsyncRelayCommand(_ => GenerateReportAsync(), _ => HasReports && !IsProcessing);
            GenerateReportCommand = _generateReportCommand;

            _printReportCommand = new AsyncRelayCommand(_ => PrintReportAsync(), _ => HasReports && !IsProcessing);
            PrintReportCommand = _printReportCommand;

            _exportCommand = new AsyncRelayCommand(_ => ExportAsync(), _ => HasReports && !IsProcessing && _rawReport != null && _rawReport.Rows.Count > 0);
            ExportCommand = _exportCommand;

            _ = LoadInitialDataAsync();
        }

        public ObservableCollection<Branch> Branches { get; } = new ObservableCollection<Branch>();
        public ObservableCollection<SalesReportTypeDto> ReportTypes { get; } = new ObservableCollection<SalesReportTypeDto>();

        private Branch _selectedBranch;
        public Branch SelectedBranch
        {
            get => _selectedBranch;
            set => SetProperty(ref _selectedBranch, value);
        }

        private DateTime _startDate;
        public DateTime StartDate
        {
            get => _startDate;
            set => SetProperty(ref _startDate, value);
        }

        private DateTime _endDate;
        public DateTime EndDate
        {
            get => _endDate;
            set => SetProperty(ref _endDate, value);
        }

        public bool HasReports => ReportTypes.Count > 0;
        public bool HasNoReports => !HasReports;

        private bool CanRun(string reportKey)
        {
            string permission;
            switch (reportKey)
            {
                case SalesReportService.SalesSummaryKey: permission = ReportPermissions.SalesSummary; break;
                case SalesReportService.SalesDetailKey: permission = ReportPermissions.SalesDetail; break;
                case SalesReportService.PaymentModeWiseKey: permission = ReportPermissions.SalesPaymentMode; break;
                case SalesReportService.SalesReturnDetailKey: permission = ReportPermissions.SalesReturnDetail; break;
                default: return false;
            }

            return _userSessionService.HasPermission(ReportPermissions.NavSales) &&
                   _userSessionService.HasPermission(ReportPermissions.SalesView) &&
                   _userSessionService.HasPermission(permission);
        }

        private bool EnsurePermitted(string reportKey)
        {
            if (CanRun(reportKey))
                return true;

            MessageBox.Show("You do not have permission to run this report.", "Access Denied", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private SalesReportTypeDto _selectedReportType;
        public SalesReportTypeDto SelectedReportType
        {
            get => _selectedReportType;
            set
            {
                if (SetProperty(ref _selectedReportType, value))
                    ReportTitle = value?.DisplayName ?? "Sales Reports";
            }
        }

        private DataView _reportRows;
        public DataView ReportRows
        {
            get => _reportRows;
            set => SetProperty(ref _reportRows, value);
        }

        private int _recordCount;
        public int RecordCount
        {
            get => _recordCount;
            set => SetProperty(ref _recordCount, value);
        }

        private decimal _totalSalesAmount;
        public decimal TotalSalesAmount
        {
            get => _totalSalesAmount;
            set => SetProperty(ref _totalSalesAmount, value);
        }

        private string _reportTitle;
        public string ReportTitle
        {
            get => _reportTitle;
            set => SetProperty(ref _reportTitle, value);
        }

        private ISeries[] _dailySalesSeries = new ISeries[0];
        public ISeries[] DailySalesSeries
        {
            get => _dailySalesSeries;
            set => SetProperty(ref _dailySalesSeries, value);
        }

        private Axis[] _dailySalesXAxes = new Axis[0];
        public Axis[] DailySalesXAxes
        {
            get => _dailySalesXAxes;
            set => SetProperty(ref _dailySalesXAxes, value);
        }

        private ISeries[] _paymentBreakdownSeries = new ISeries[0];
        public ISeries[] PaymentBreakdownSeries
        {
            get => _paymentBreakdownSeries;
            set => SetProperty(ref _paymentBreakdownSeries, value);
        }

        private string _recordCountNote = string.Empty;
        public string RecordCountNote
        {
            get => _recordCountNote;
            set => SetProperty(ref _recordCountNote, value);
        }

        private string _totalAmountLabel = "Total Amount";
        public string TotalAmountLabel
        {
            get => _totalAmountLabel;
            set => SetProperty(ref _totalAmountLabel, value);
        }

        private string _gridFooter = string.Empty;
        public string GridFooter
        {
            get => _gridFooter;
            set
            {
                if (SetProperty(ref _gridFooter, value))
                    OnPropertyChanged(nameof(HasGridFooter));
            }
        }

        public bool HasGridFooter => !string.IsNullOrEmpty(_gridFooter);

        private string _trendTitle = "Daily Sales Trend";
        public string TrendTitle
        {
            get => _trendTitle;
            set => SetProperty(ref _trendTitle, value);
        }

        private Axis[] _dailySalesYAxes = new Axis[0];
        public Axis[] DailySalesYAxes
        {
            get => _dailySalesYAxes;
            set => SetProperty(ref _dailySalesYAxes, value);
        }

        private bool _hasTrendData;
        public bool HasTrendData
        {
            get => _hasTrendData;
            set
            {
                if (SetProperty(ref _hasTrendData, value))
                    OnPropertyChanged(nameof(IsTrendEmpty));
            }
        }
        public bool IsTrendEmpty => !_hasTrendData;

        private bool _hasPaymentData;
        public bool HasPaymentData
        {
            get => _hasPaymentData;
            set
            {
                if (SetProperty(ref _hasPaymentData, value))
                    OnPropertyChanged(nameof(IsPaymentEmpty));
            }
        }
        public bool IsPaymentEmpty => !_hasPaymentData;

        private KpiCard[] _accountantKpis = new KpiCard[0];
        public KpiCard[] AccountantKpis
        {
            get => _accountantKpis;
            set => SetProperty(ref _accountantKpis, value);
        }

        private KpiCard[] _managerKpis = new KpiCard[0];
        public KpiCard[] ManagerKpis
        {
            get => _managerKpis;
            set => SetProperty(ref _managerKpis, value);
        }

        private bool _isProcessing;
        public bool IsProcessing
        {
            get => _isProcessing;
            set
            {
                if (SetProperty(ref _isProcessing, value))
                {
                    _generateReportCommand?.RaiseCanExecuteChanged();
                    _printReportCommand?.RaiseCanExecuteChanged();
                    _exportCommand?.RaiseCanExecuteChanged();
                }
            }
        }

        public ICommand GenerateReportCommand { get; }
        public ICommand PrintReportCommand { get; }
        public ICommand ExportCommand { get; }

        private async Task LoadInitialDataAsync()
        {
            try
            {
                IsProcessing = true;
                ErrorMessage = string.Empty;

                Branches.Clear();
                Branches.Add(new Branch { Id = 0, Name = "ALL BRANCHES", IsActive = true });

                var branches = await _branchRepository.GetAllAsync();
                foreach (var branch in branches.Where(b => b.IsActive).OrderBy(b => b.Name))
                    Branches.Add(branch);

                SelectedBranch = Branches.FirstOrDefault(b => b.Id == _userSessionService.BranchId)
                    ?? Branches.FirstOrDefault();
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Sales reports initialization failed: {ex}");
                ErrorMessage = $"Init Failed: {ex.Message}";
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private async Task GenerateReportAsync()
        {
            if (!ValidateFilters() || !EnsurePermitted(SelectedReportType.Key))
                return;

            try
            {
                IsProcessing = true;
                ErrorMessage = string.Empty;

                var request = CreateRequest();
                var selectedKey = SelectedReportType.Key;
                var cache = new System.Collections.Generic.Dictionary<string, DataTable>();

                async Task<DataTable> LoadAsync(string key)
                {
                    if (!cache.TryGetValue(key, out var table))
                    {
                        table = await _salesReportService.GenerateReportAsync(key, request);
                        cache[key] = table;
                    }
                    return table;
                }

                var selectedReport = await LoadAsync(selectedKey);
                _rawReport = selectedReport;

                var displayTable = selectedKey == SalesReportService.SalesSummaryKey
                    ? SalesReportAnalytics.BuildSummaryBreakdown(selectedReport)
                    : null;
                displayTable = displayTable ?? SalesReportAnalytics.BuildDisplayTable(
                    selectedReport,
                    selectedKey == SalesReportService.SalesDetailKey);
                RecordCountNote = selectedKey == SalesReportService.SalesSummaryKey && displayTable != null && displayTable.TableName == "SalesSummaryBreakdown"
                    ? $"{displayTable.Rows.Count} categories grouped from {selectedReport.Rows.Count} SP item rows"
                    : $"{selectedReport.Rows.Count} SP rows";

                ReportRows = (displayTable ?? selectedReport).DefaultView;
                UpdateSummaryMetrics(selectedReport, displayTable);
                _exportCommand?.RaiseCanExecuteChanged();

                var summary = await LoadAsync(SalesReportService.SalesSummaryKey);
                var detail = await LoadAsync(SalesReportService.SalesDetailKey);
                var payment = await LoadAsync(SalesReportService.PaymentModeWiseKey);
                var returns = await LoadAsync(SalesReportService.SalesReturnDetailKey);
                _lastPaymentReport = payment;

                BuildDailySalesTrend(SalesReportAnalytics.BuildTrend(detail, returns, StartDate, EndDate));

                var totals = SalesReportAnalytics.BuildTotals(summary, detail, returns);
                var slices = SalesReportAnalytics.BuildPaymentSlices(summary, payment, totals.Net);
                BuildPaymentBreakdown(slices);

                SalesReportAnalytics.BuildKpis(totals, slices, out var accountant, out var manager, out _, out _);
                GridFooter = selectedKey == SalesReportService.SalesReturnDetailKey ? string.Empty : SalesReportAnalytics.BuildFooter(
                    displayTable ?? selectedReport,
                    totals,
                    selectedKey == SalesReportService.SalesSummaryKey || selectedKey == SalesReportService.SalesDetailKey);
                AccountantKpis = accountant;
                ManagerKpis = manager;

                if (selectedReport.Rows.Count == 0)
                    MessageBox.Show("No records found for the selected sales report filters.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Sales report generation failed: {ex}");
                ErrorMessage = $"Error: {ex.Message}";
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private async Task PrintReportAsync()
        {
            if (!ValidateFilters() || !EnsurePermitted(SelectedReportType.Key))
                return;

            if (RecordCount == 0)
            {
                MessageBox.Show("Please generate a report before printing.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var saveDialog = new SaveFileDialog
            {
                Filter = "PDF Files (*.pdf)|*.pdf",
                FileName = $"{SelectedReportType.Key}_{DateTime.Now:yyyyMMdd_HHmm}.pdf",
                Title = $"Save {SelectedReportType.DisplayName}"
            };

            if (saveDialog.ShowDialog() != true)
                return;

            try
            {
                IsProcessing = true;
                ErrorMessage = string.Empty;

                var request = CreateRequest();
                var reportKey = SelectedReportType.Key;
                var filePath = saveDialog.FileName;

                await Task.Run(() => _reportService.PrintSalesReport(reportKey, request.UserId, request.BranchId, request.StartDate, request.EndDate, filePath));

                if (MessageBox.Show("Report saved. Open now?", "Success", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Report Not Ready", MessageBoxButton.OK, MessageBoxImage.Information);
                ErrorMessage = "Report template missing.";
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Sales report print failed: {ex}");
                ErrorMessage = $"Print Error: {ex.Message}";
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private async Task ExportAsync()
        {
            // Excel export always writes the Sales Summary
            if (!ValidateFilters() || !EnsurePermitted(SalesReportService.SalesSummaryKey))
                return;

            if (SelectedReportType?.Key != SalesReportService.SalesSummaryKey)
            {
                MessageBox.Show("Excel export is available for the Sales Summary report.", "Export Excel", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_rawReport == null || _rawReport.Rows.Count == 0)
            {
                MessageBox.Show("Please generate a Sales Summary report before exporting.", "Export Excel", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var saveDialog = new SaveFileDialog
            {
                Filter = "Excel Files (*.xlsx)|*.xlsx",
                FileName = $"SalesSummary_{StartDate:yyyyMMdd}_{EndDate:yyyyMMdd}.xlsx",
                Title = "Export Sales Summary to Excel"
            };

            if (saveDialog.ShowDialog() != true)
                return;

            try
            {
                IsProcessing = true;
                ErrorMessage = string.Empty;

                var table = CreateSalesSummaryExportTable(_rawReport);
                var companyName = GetFirstString(table, "CompanyName")
                    ?? (SelectedBranch != null && SelectedBranch.Id > 0 ? SelectedBranch.Name : "Nexora");
                var filePath = saveDialog.FileName;

                await Task.Run(() => _excelService.ExportSalesSummaryReport(table, companyName, StartDate, EndDate, filePath));

                if (MessageBox.Show("Excel report saved. Open now?", "Export Excel", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Sales summary Excel export failed: {ex}");
                MessageBox.Show($"Failed to export Sales Summary report: {ex.Message}", "Export Excel", MessageBoxButton.OK, MessageBoxImage.Error);
                ErrorMessage = $"Export Error: {ex.Message}";
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private bool ValidateFilters()
        {
            if (SelectedBranch == null)
            {
                MessageBox.Show("Please select a Branch.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (SelectedReportType == null)
            {
                MessageBox.Show("Please select a Report Type.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (StartDate > EndDate)
            {
                MessageBox.Show("Start Date cannot be after End Date.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private SalesReportRequestDto CreateRequest()
        {
            return new SalesReportRequestDto
            {
                UserId = _userSessionService.UserId,
                BranchId = SelectedBranch != null && SelectedBranch.Id > 0 ? (int?)SelectedBranch.Id : null,
                StartDate = StartDate,
                EndDate = EndDate
            };
        }

        private DataTable CreateSalesSummaryExportTable(DataTable source)
        {
            var table = CreateWritableCopy(source);
            if (table.Rows.Count == 0)
                return table;

            var hasSalesSummaryPayModeColumns =
                FindColumn(table, "PayModeCashTotal", "CashTotal", "CashAmount") != null ||
                FindColumn(table, "PayModeCardTotal", "CardTotal", "CardAmount") != null ||
                FindColumn(table, "PayModeBankTransferTotal", "BankTransferTotal", "BankTransferAmount") != null;

            decimal cashTotal;
            decimal cardTotal;
            decimal bankTransferTotal;

            if (hasSalesSummaryPayModeColumns)
            {
                ResolvePaymentTotals(table, out cashTotal, out cardTotal, out bankTransferTotal);
            }
            else if (_lastPaymentReport != null && _lastPaymentReport.Rows.Count > 0)
            {
                ResolvePaymentTotals(_lastPaymentReport, out cashTotal, out cardTotal, out bankTransferTotal);
            }
            else
            {
                cashTotal = 0m;
                cardTotal = 0m;
                bankTransferTotal = 0m;
            }

            EnsureColumn(table, "PayModeCashTotal");
            EnsureColumn(table, "PayModeCardTotal");
            EnsureColumn(table, "PayModeBankTransferTotal");

            table.Rows[0]["PayModeCashTotal"] = cashTotal;
            table.Rows[0]["PayModeCardTotal"] = cardTotal;
            table.Rows[0]["PayModeBankTransferTotal"] = bankTransferTotal;

            return table;
        }

        private static DataTable CreateWritableCopy(DataTable source)
        {
            var table = source.Clone();

            foreach (DataColumn column in table.Columns)
            {
                if (string.IsNullOrEmpty(column.Expression))
                    column.ReadOnly = false;
            }

            foreach (DataRow row in source.Rows)
                table.ImportRow(row);

            return table;
        }

        private static void EnsureColumn(DataTable table, string columnName)
        {
            if (!table.Columns.Contains(columnName))
                table.Columns.Add(columnName, typeof(decimal));
        }

        private static string GetFirstString(DataTable table, string columnName)
        {
            if (table == null || string.IsNullOrEmpty(columnName) || !table.Columns.Contains(columnName))
                return null;

            foreach (DataRow row in table.Rows)
            {
                var value = Convert.ToString(row[columnName]);
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }

            return null;
        }

        private static void ResolvePaymentTotals(DataTable table, out decimal cashTotal, out decimal cardTotal, out decimal bankTransferTotal)
        {
            cashTotal = 0m;
            cardTotal = 0m;
            bankTransferTotal = 0m;

            var directCashColumn = FindColumn(table, "PayModeCashTotal", "CashTotal", "CashAmount");
            var directCardColumn = FindColumn(table, "PayModeCardTotal", "CardTotal", "CardAmount");
            var directBankTransferColumn = FindColumn(table, "PayModeBankTransferTotal", "BankTransferTotal", "BankTransferAmount");

            if (directCashColumn != null || directCardColumn != null || directBankTransferColumn != null)
            {
                cashTotal = GetFirstNonZeroDecimal(table, directCashColumn);
                cardTotal = GetFirstNonZeroDecimal(table, directCardColumn);
                bankTransferTotal = GetFirstNonZeroDecimal(table, directBankTransferColumn);
                return;
            }

            var methodColumn = FindColumn(table, "PaymentMethod", "PaymentMode", "PaymentType", "Mode");
            var amountColumn = FindColumn(table, "Amount", "TotalAmount", "NetAmount", "PaidAmount", "SalesAmount");

            if (methodColumn == null || amountColumn == null)
                return;

            foreach (DataRow row in table.Rows)
            {
                var method = Convert.ToString(row[methodColumn]) ?? string.Empty;
                var amount = GetDecimal(row, amountColumn);
                var normalizedMethod = method.Trim().ToUpperInvariant();

                if (normalizedMethod.Contains("CASH"))
                    cashTotal += amount;
                else if (normalizedMethod.Contains("CARD"))
                    cardTotal += amount;
                else if (normalizedMethod.Contains("BANK") || normalizedMethod.Contains("TRANSFER"))
                    bankTransferTotal += amount;
            }
        }

        private static decimal GetFirstNonZeroDecimal(DataTable table, string columnName)
        {
            if (string.IsNullOrEmpty(columnName))
                return 0m;

            foreach (DataRow row in table.Rows)
            {
                var value = GetDecimal(row, columnName);
                if (value != 0m)
                    return value;
            }

            return 0m;
        }

        /// <summary>Charts are painted by SkiaSharp, not WPF, so they must be rebuilt with the new theme colours.</summary>
        private void OnThemeChanged(object sender, EventArgs e)
        {
            if (_lastTrend != null)
                BuildDailySalesTrend(_lastTrend);
            if (_lastPaymentSlices != null)
                BuildPaymentBreakdown(_lastPaymentSlices);
        }

        private SKColor ThemeColor(string resourceKey)
        {
            var c = _themeService.GetColor(resourceKey);
            return new SKColor(c.R, c.G, c.B, c.A);
        }

        private void BuildDailySalesTrend(TrendResult trend)
        {
            _lastTrend = trend;
            TrendTitle = trend.Title;

            if (!trend.HasData)
            {
                HasTrendData = false;
                DailySalesSeries = new ISeries[0];
                DailySalesXAxes = new Axis[0];
                DailySalesYAxes = new Axis[0];
                return;
            }

            var brand = ChartPalette.Series(_themeService, 0);
            var secondary = ChartPalette.Series(_themeService, 1);
            var danger = ThemeColor("Color.Danger"); // returns keep their meaning colour

            var gross = trend.Buckets.Select(b => (double)b.Gross).ToArray();
            var net = trend.Buckets.Select(b => (double)b.Net).ToArray();
            var returns = trend.Buckets.Select(b => (double)b.Returns).ToArray();

            ISeries grossSeries = trend.IsHourly
                ? (ISeries)new ColumnSeries<double>
                {
                    Name = "Gross Sales",
                    Values = gross,
                    Fill = new SolidColorPaint(brand),
                    MaxBarWidth = 28
                }
                : new LineSeries<double>
                {
                    Name = "Gross Sales",
                    Values = gross,
                    GeometrySize = 7,
                    Fill = null,
                    Stroke = new SolidColorPaint(brand) { StrokeThickness = 2 },
                    GeometryStroke = new SolidColorPaint(brand) { StrokeThickness = 2 },
                    GeometryFill = new SolidColorPaint(SKColors.White)
                };

            DailySalesSeries = new ISeries[]
            {
                new ColumnSeries<double>
                {
                    Name = "Returns",
                    Values = returns,
                    Fill = new SolidColorPaint(danger.WithAlpha(190)),
                    MaxBarWidth = 28
                },
                grossSeries,
                new LineSeries<double>
                {
                    Name = trend.NetLabel,
                    Values = net,
                    GeometrySize = 7,
                    Fill = null,
                    Stroke = new SolidColorPaint(secondary) { StrokeThickness = 2 },
                    GeometryStroke = new SolidColorPaint(secondary) { StrokeThickness = 2 },
                    GeometryFill = new SolidColorPaint(SKColors.White)
                }
            };

            DailySalesXAxes = new[]
            {
                new Axis { Labels = trend.Buckets.Select(b => b.Label).ToArray(), LabelsRotation = trend.Buckets.Count > 12 ? 30 : 0 }
            };
            DailySalesYAxes = new[]
            {
                new Axis { MinLimit = 0, Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture) }
            };

            HasTrendData = true;
        }

        private void BuildPaymentBreakdown(System.Collections.Generic.IList<PaymentSlice> slices)
        {
            _lastPaymentSlices = slices;
            var total = slices.Sum(s => s.Amount);

            if (slices.Count == 0 || total <= 0m)
            {
                HasPaymentData = false;
                PaymentBreakdownSeries = new ISeries[0];
                return;
            }

            // Distinct chart hues from the active theme (Chart1..Chart4).
            var palette = new System.Collections.Generic.Dictionary<string, SKColor>
            {
                { "CASH", ChartPalette.Series(_themeService, 0) },
                { "CARD", ChartPalette.Series(_themeService, 1) },
                { "BANK_TRANSFER", ChartPalette.Series(_themeService, 2) },
                { "CREDIT", ChartPalette.Series(_themeService, 3) }
            };
            var fallback = ThemeColor("Color.DisabledText");

            PaymentBreakdownSeries = slices
                .Select(slice =>
                {
                    var percent = slice.Amount / total;
                    var text = $"{slice.Method}: {slice.Amount:N2} ({percent:P1})";
                    var color = palette.TryGetValue(slice.Method, out var mapped) ? mapped : fallback;

                    return (ISeries)new PieSeries<double>
                    {
                        Name = text,
                        Values = new[] { (double)slice.Amount },
                        Fill = new SolidColorPaint(color),
                        ToolTipLabelFormatter = point => text
                    };
                })
                .ToArray();

            HasPaymentData = true;
        }

        private void UpdateSummaryMetrics(DataTable raw, DataTable display)
        {
            if (SelectedReportType?.Key == SalesReportService.SalesReturnDetailKey)
            {
                TotalAmountLabel = "Total Refund";
                GridFooter = string.Empty;
                UpdateSalesReturnSummaryMetrics(raw);
                return;
            }

            var table = display ?? raw;
            SalesReportAnalytics.ResolveRecordMetrics(table, out var records, out var total, out var label);
            RecordCount = records;
            TotalSalesAmount = total;
            TotalAmountLabel = label;
        }

        private void UpdateSalesReturnSummaryMetrics(DataTable table)
        {
            var returnNumberColumn = FindColumn(table, "ReturnNumber");
            var headerRefundColumn = FindColumn(table, "HeaderTotalRefund");

            if (table == null || table.Rows.Count == 0 || returnNumberColumn == null)
            {
                RecordCount = 0;
                TotalSalesAmount = 0m;
                return;
            }

            var returnGroups = table.Rows.Cast<DataRow>()
                .Where(row => row[returnNumberColumn] != DBNull.Value)
                .GroupBy(row => Convert.ToString(row[returnNumberColumn]))
                .Where(group => !string.IsNullOrWhiteSpace(group.Key))
                .ToList();

            RecordCount = returnGroups.Count;

            if (headerRefundColumn != null)
            {
                TotalSalesAmount = returnGroups.Sum(group => GetDecimal(group.First(), headerRefundColumn));
                return;
            }

            var lineRefundColumn = FindColumn(table, "LineRefundAmount");
            TotalSalesAmount = lineRefundColumn == null
                ? 0m
                : table.Rows.Cast<DataRow>().Sum(row => GetDecimal(row, lineRefundColumn));
        }

        private static string FindColumn(DataTable table, params string[] candidates)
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

        private static decimal GetDecimal(DataRow row, string columnName)
        {
            if (row == null || string.IsNullOrEmpty(columnName) || row[columnName] == DBNull.Value)
                return 0m;

            decimal value;
            return decimal.TryParse(Convert.ToString(row[columnName]), NumberStyles.Any, CultureInfo.CurrentCulture, out value)
                ? value
                : 0m;
        }
    }
}
