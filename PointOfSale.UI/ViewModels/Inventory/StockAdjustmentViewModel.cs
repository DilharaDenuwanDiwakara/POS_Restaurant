using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CrystalDecisions.Shared;
using Microsoft.Win32;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Inventory;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Inventory;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using StockAdjustmentReport = PointOfSale.UI.Reports.StockAdjustment;

namespace PointOfSale.UI.ViewModels.Inventory
{
    public class StockAdjustmentViewModel : BaseViewModel, INavigationGuard
    {
        private readonly IStockAdjustmentRepository _stockAdjustmentRepository;
        private readonly IProductRepository _productRepository;
        private readonly IInventoryRepository _inventoryRepository;
        private readonly IUserSessionService _userSessionService;
        private readonly IDialogService _dialogService;
        private const string DefaultAction = "REDUCE";

        private StockAdjustmentLine _editingLine;
        private bool _isReloading;
        private int _stockRequest;
        private bool _productTouched, _quantityTouched, _reasonTouched, _remarkTouched, _addAttempted;

        public StockAdjustmentViewModel(
            IProductRepository productRepository,
            IDialogService dialogService,
            IStockAdjustmentRepository stockAdjustmentRepository,
            IInventoryRepository inventoryRepository,
            IUserSessionService userSessionService)
        {
            _stockAdjustmentRepository = stockAdjustmentRepository ?? throw new ArgumentNullException(nameof(stockAdjustmentRepository));
            _inventoryRepository = inventoryRepository ?? throw new ArgumentNullException(nameof(inventoryRepository));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
            _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

            Locations = new ObservableCollection<Location>();
            Products = new ObservableCollection<Product>();
            StockAdjustmentLines = new ObservableCollection<StockAdjustmentLine>();
            AdjustmentHistory = new ObservableCollection<StockAdjustmentHeaderDto>();
            AddorDeduct = new ObservableCollection<string> { "ADD", "REDUCE" };

            AddLineCommand = new RelayCommand(_ => AddLine(), _ => CanAddLine);
            RemoveLineCommand = new RelayCommand<StockAdjustmentLine>(RemoveLine);
            CancelEditCommand = new RelayCommand(_ => ClearItemEntry(), _ => !IsBusy);
            ClearCommand = new RelayCommand(_ => Clear(), _ => !IsBusy);
            RefreshCommand = new AsyncRelayCommand(async _ => await LoadDependenciesAsync(), _ => !IsBusy);
            SaveCommand = new AsyncRelayCommand(async _ => await ExecuteSaveAsync(), _ => CanExecuteSave());
            SearchCommand = new AsyncRelayCommand(async _ => await SearchAdjustmentHistoryAsync(), _ => !IsBusy);

            SelectedAddOrDeduct = DefaultAction;
            _ = LoadDependenciesAsync();
        }

        public ObservableCollection<Location> Locations { get; }
        public ObservableCollection<Product> Products { get; }
        public ObservableCollection<StockAdjustmentLine> StockAdjustmentLines { get; }
        public ObservableCollection<StockAdjustmentHeaderDto> AdjustmentHistory { get; }
        public ObservableCollection<string> AddorDeduct { get; }
        public IReadOnlyList<string> Reasons => StockAdjustmentReasons.All;

        // Display only: the save procedure always uses server time.
        public DateTime AdjustDate => DateTime.Today;

        private Location _selectedLocation;
        public Location SelectedLocation
        {
            get => _selectedLocation;
            set => ChangeLocation(value);
        }

        private string _note;
        public string Note
        {
            get => _note;
            set
            {
                if (SetProperty(ref _note, value))
                {
                    ValidateNote();
                    RefreshCommands();
                }
            }
        }

        private DateTime _searchDateFrom = DateTime.Today;
        public DateTime SearchDateFrom
        {
            get => _searchDateFrom;
            set => SetProperty(ref _searchDateFrom, value);
        }

        private DateTime _searchDateTo = DateTime.Today;
        public DateTime SearchDateTo
        {
            get => _searchDateTo;
            set => SetProperty(ref _searchDateTo, value);
        }

        private int _historyLocationId;
        public int HistoryLocationId
        {
            get => _historyLocationId;
            set => SetProperty(ref _historyLocationId, value);
        }

        private Product _selectedProduct;
        public Product SelectedProduct
        {
            get => _selectedProduct;
            set
            {
                if (SetProperty(ref _selectedProduct, value))
                {
                    _productTouched = true;
                    OnPropertyChanged(nameof(Unit));
                    _ = LoadCurrentStockAsync();
                }
            }
        }

        public string Unit => SelectedProduct?.UnitMeasureCode;

        private string _productText;
        /// <summary>Text typed in the product box, which may not match any product yet.</summary>
        public string ProductText
        {
            get => _productText;
            set
            {
                if (SetProperty(ref _productText, value))
                    UpdateEntryState();
            }
        }

        private decimal _currentStock;
        public decimal CurrentStock
        {
            get => _currentStock;
            private set => SetProperty(ref _currentStock, value);
        }

        private bool _isStockLoading;
        public bool IsStockLoading
        {
            get => _isStockLoading;
            private set => SetProperty(ref _isStockLoading, value);
        }

        private bool _stockLoadFailed;

        private string _selectedAddOrDeduct;
        public string SelectedAddOrDeduct
        {
            get => _selectedAddOrDeduct;
            set
            {
                if (SetProperty(ref _selectedAddOrDeduct, value))
                    UpdateEntryState();
            }
        }

        private string _adjustmentQuantity;
        public string AdjustmentQuantity
        {
            get => _adjustmentQuantity;
            set
            {
                if (SetProperty(ref _adjustmentQuantity, value))
                {
                    _quantityTouched = true;
                    UpdateEntryState();
                }
            }
        }

        private string _selectedReason;
        public string SelectedReason
        {
            get => _selectedReason;
            set
            {
                if (SetProperty(ref _selectedReason, value))
                {
                    _reasonTouched = true;
                    OnPropertyChanged(nameof(RemarkMaxLength));
                    UpdateEntryState();
                }
            }
        }

        private string _remark;
        public string Remark
        {
            get => _remark;
            set
            {
                if (SetProperty(ref _remark, value))
                {
                    _remarkTouched = true;
                    UpdateEntryState();
                }
            }
        }

        public int RemarkMaxLength => StockAdjustmentReasons.MaxRemarkLength(SelectedReason);

        public bool IsEditing => _editingLine != null;

        private StockAdjustmentLine _selectedLine;
        public StockAdjustmentLine SelectedLine
        {
            get => _selectedLine;
            set => SetProperty(ref _selectedLine, value);
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsLoading));
                    RefreshCommands();
                }
            }
        }

        private bool _isOverlayVisible;
        public bool IsOverlayVisible
        {
            get => _isOverlayVisible;
            private set
            {
                if (SetProperty(ref _isOverlayVisible, value))
                    OnPropertyChanged(nameof(IsLoading));
            }
        }

        public bool IsLoading => IsBusy && !IsOverlayVisible;

        public ICommand AddLineCommand { get; }
        public ICommand RemoveLineCommand { get; }
        public ICommand CancelEditCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand SearchCommand { get; }
        public AsyncRelayCommand SaveCommand { get; }

        public bool CanAddLine => !IsBusy && GetAddBlocker().Message == null;

        /// <summary>Why Add is disabled, when the reason is not already shown beside its field.</summary>
        public string AddBlockedReason
        {
            get
            {
                var hasInput = SelectedProduct != null
                    || SelectedReason != null
                    || !string.IsNullOrWhiteSpace(ProductText)
                    || !string.IsNullOrWhiteSpace(AdjustmentQuantity)
                    || !string.IsNullOrWhiteSpace(Remark);
                if (!hasInput && !_addAttempted)
                    return null;

                var blocker = GetAddBlocker();
                return blocker.Field != null && GetErrors(blocker.Field) != null ? null : blocker.Message;
            }
        }

        private bool CanExecuteSave()
        {
            return !IsBusy
                && SelectedLocation != null
                && StockAdjustmentLines.Any()
                && GetErrors(nameof(Note)) == null;
        }

        public bool ConfirmLeave() =>
            !StockAdjustmentLines.Any()
            || _dialogService.ShowConfirmation("The adjustment has unsaved lines. Leave and discard them?", "Stock Adjustment");

        private async Task LoadDependenciesAsync()
        {
            try
            {
                IsBusy = true;
                var previousLocation = SelectedLocation;
                var branchId = _userSessionService.BranchId;
                var locationsTask = _inventoryRepository.GetLocationsByBranchAsync(branchId);
                var productsTask = _productRepository.GetProductsByBranchAsync(branchId);
                await Task.WhenAll(locationsTask, productsTask);
                var locations = (await locationsTask).ToList();
                var products = (await productsTask).ToList();

                Application.Current.Dispatcher.Invoke(() =>
                {
                    // Rebuilding the lists empties the bound selections; that is not a user change.
                    _isReloading = true;
                    try
                    {
                        ClearItemEntry();
                        // Deselect before rebuilding, or the ComboBox keeps a blank half-applied selection.
                        _selectedLocation = null;
                        OnPropertyChanged(nameof(SelectedLocation));
                        Locations.Clear();
                        foreach (var location in locations)
                        {
                            Locations.Add(location);
                        }

                        Products.Clear();
                        foreach (var product in products)
                        {
                            Products.Add(product);
                        }
                    }
                    finally
                    {
                        _isReloading = false;
                    }

                    var current = Locations.FirstOrDefault(x => x.Id == previousLocation?.Id);
                    if (current == null)
                    {
                        StockAdjustmentLines.Clear();
                        current = Locations.FirstOrDefault();
                    }

                    _selectedLocation = current;
                    OnPropertyChanged(nameof(SelectedLocation));
                    UpdateEntryState();

                    if (HistoryLocationId <= 0 && Locations.Any())
                    {
                        HistoryLocationId = Locations.First().Id;
                    }
                });

                await SearchAdjustmentHistoryAsync(manageBusy: false);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load stock adjustment data: {ex.Message}", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ChangeLocation(Location value)
        {
            if (_isReloading || Equals(_selectedLocation, value))
                return;

            if (StockAdjustmentLines.Any())
            {
                var confirmed = value != null && (value.Id == _selectedLocation?.Id || _dialogService.ShowConfirmation(
                    $"Changing the location will remove {StockAdjustmentLines.Count} line(s). Continue?", "Stock Adjustment"));

                if (!confirmed)
                {
                    // Deferred so the ComboBox reads the old value back after it finishes writing the new one.
                    Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => OnPropertyChanged(nameof(SelectedLocation))));
                    return;
                }

                if (value.Id != _selectedLocation?.Id)
                {
                    StockAdjustmentLines.Clear();
                    if (IsEditing)
                        ClearItemEntry();
                }
            }

            _selectedLocation = value;
            OnPropertyChanged(nameof(SelectedLocation));
            _ = LoadCurrentStockAsync();
        }

        private async Task LoadCurrentStockAsync()
        {
            // Only the latest request may set the figure used to check REDUCE.
            var request = ++_stockRequest;
            var product = SelectedProduct;
            var location = SelectedLocation;

            CurrentStock = 0;
            _stockLoadFailed = false;
            IsStockLoading = product != null && location != null;
            UpdateEntryState();

            if (!IsStockLoading)
                return;

            try
            {
                var list = await _stockAdjustmentRepository.GetAvailableQty(location.Id, product.ProductId);
                if (request != _stockRequest)
                    return;

                CurrentStock = list?.FirstOrDefault()?.Quantity ?? 0;
            }
            catch (Exception ex)
            {
                if (request != _stockRequest)
                    return;

                _stockLoadFailed = true;
                MessageBox.Show($"Failed to load current stock: {ex.Message}", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            IsStockLoading = false;
            UpdateEntryState();
        }

        public void EditLine(StockAdjustmentLine line)
        {
            if (IsBusy || line == null || !StockAdjustmentLines.Contains(line))
                return;

            var product = Products.FirstOrDefault(x => x.ProductId == line.ProductId);
            if (product == null)
                return;

            ClearItemEntry();
            SetEditingLine(line);
            SelectedProduct = product;
            SelectedAddOrDeduct = line.Action;
            AdjustmentQuantity = line.AdjustmentQuantity.ToString("0.###", CultureInfo.InvariantCulture);
            SelectedReason = line.ReasonType;
            Remark = line.Remark;
        }

        /// <summary>Adds or updates the line, or shows every field message when the entry is not valid.</summary>
        public bool AddLine()
        {
            if (!CanAddLine)
            {
                _addAttempted = true;
                UpdateEntryState();
                return false;
            }

            TryParseQuantity(out var quantity);
            var line = new StockAdjustmentLine
            {
                ProductId = SelectedProduct.ProductId,
                ProductName = SelectedProduct.ProductName,
                ProductCode = SelectedProduct.ProductCode,
                Unit = SelectedProduct.UnitMeasureCode,
                CurrentStock = CurrentStock,
                AdjustmentQuantity = quantity,
                Quantity = IsReduce ? -quantity : quantity,
                Action = SelectedAddOrDeduct,
                ReasonType = SelectedReason,
                Remark = Remark?.Trim(),
                Reason = StockAdjustmentReasons.Combine(SelectedReason, Remark)
            };

            if (IsEditing)
                StockAdjustmentLines[StockAdjustmentLines.IndexOf(_editingLine)] = line;
            else
                StockAdjustmentLines.Add(line);

            ClearItemEntry();
            return true;
        }

        private void RemoveLine(StockAdjustmentLine line)
        {
            if (line == null)
                return;

            StockAdjustmentLines.Remove(line);
            if (ReferenceEquals(line, _editingLine))
                ClearItemEntry();
            UpdateEntryState();
        }

        private void Clear()
        {
            if (StockAdjustmentLines.Any()
                && !_dialogService.ShowConfirmation($"Remove {StockAdjustmentLines.Count} unsaved line(s)?", "Stock Adjustment"))
                return;

            ClearAll();
        }

        private async Task ExecuteSaveAsync()
        {
            if (!CanExecuteSave())
                return;

            var message = $"Save {StockAdjustmentLines.Count} line(s) for {SelectedLocation.Name}?";
            if (IsEditing)
                message += "\n\nThe line being edited has not been updated. Its previous values will be saved.";

            if (!_dialogService.ShowConfirmation(message, "Stock Adjustment"))
                return;

            long stockAdjustmentId = 0;

            try
            {
                IsOverlayVisible = true;
                IsBusy = true;

                var stockAdjustment = new StockAdjustment
                {
                    BranchId = _userSessionService.BranchId,
                    UserId = _userSessionService.UserId,
                    LocationId = SelectedLocation.Id,
                    AdjustDate = AdjustDate,
                    Reason = Note?.Trim(),
                    Note = Note?.Trim(),
                    Lines = StockAdjustmentLines.ToList()
                };

                stockAdjustmentId = await _stockAdjustmentRepository.CreateAsync(stockAdjustment);
                //MessageBox.Show("Stock adjustment saved successfully.", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Information);
                ClearAll();
                await SearchAdjustmentHistoryAsync(manageBusy: false);

                try
                {
                    await GenerateStockAdjustmentReportAsync(stockAdjustmentId);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Stock adjustment saved, but the report could not be generated: {ex.Message}", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                var context = stockAdjustmentId > 0
                    ? "Stock adjustment saved, but report processing failed"
                    : "Failed to save stock adjustment";

                MessageBox.Show($"{context}: {ex.Message}", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                IsOverlayVisible = false;
            }
        }

        private async Task GenerateStockAdjustmentReportAsync(long stockAdjustmentId)
        {
            if (stockAdjustmentId <= 0)
            {
                throw new InvalidOperationException($"Invalid StockAdjustmentId returned from save operation: {stockAdjustmentId}.");
            }

            var reportData = await _stockAdjustmentRepository.GetStockAdjustmentReportAsync(stockAdjustmentId);
            if (reportData == null || reportData.Rows.Count == 0)
            {
                throw new Exception("The report query returned 0 rows. Check the StockAdjustmentId parameter.");
            }

            var saveDialog = new SaveFileDialog
            {
                Filter = "PDF Files (*.pdf)|*.pdf",
                FileName = $"StockAdjustment_{stockAdjustmentId}_{DateTime.Now:yyyyMMdd_HHmm}.pdf",
                Title = "Save Stock Adjustment Report"
            };

            if (saveDialog.ShowDialog() == true)
            {
                await Task.Run(() => ExportStockAdjustmentReportToDisk(
                    reportData, saveDialog.FileName, stockAdjustmentId));
            }
        }

        private void ExportStockAdjustmentReportToDisk(
            System.Data.DataTable reportData,
            string filePath,
            long stockAdjustmentId)
        {
            using (var reportDocument = new StockAdjustmentReport())
            {
                reportDocument.SetDataSource(reportData);
                TrySetStockAdjustmentIdParameter(reportDocument, stockAdjustmentId);
                reportDocument.ExportToDisk(ExportFormatType.PortableDocFormat, filePath);
            }

            Application.Current.Dispatcher.Invoke(() =>
            {
                if (MessageBox.Show("Report saved. Open now?", "Success", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
                }
            });
        }

        private static void TrySetStockAdjustmentIdParameter(StockAdjustmentReport reportDocument, long stockAdjustmentId)
        {
            try
            {
                reportDocument.SetParameterValue("@StockAdjustmentId", stockAdjustmentId);
            }
            catch
            {
                // The report is already bound to the retrieved data when no runtime parameter is exposed.
            }
        }

        private bool IsReduce => string.Equals(SelectedAddOrDeduct, "REDUCE", StringComparison.OrdinalIgnoreCase);

        private bool TryParseQuantity(out decimal quantity) =>
            decimal.TryParse(AdjustmentQuantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out quantity);

        private string GetProductError()
        {
            if (SelectedProduct == null)
                return "Select a product.";

            var duplicate = StockAdjustmentLines.Any(x => x.ProductId == SelectedProduct.ProductId && !ReferenceEquals(x, _editingLine));
            return duplicate ? "Already in the list. Double-click its line to edit it." : null;
        }

        private string GetQuantityError()
        {
            if (string.IsNullOrWhiteSpace(AdjustmentQuantity))
                return "Enter a quantity.";

            if (!Regex.IsMatch(AdjustmentQuantity, @"^\d*\.?\d{0,3}$") || !TryParseQuantity(out var quantity))
                return "Max 3 decimals.";

            if (quantity <= 0)
                return "Must be above 0.";

            if (IsReduce && SelectedProduct != null && !IsStockLoading && !_stockLoadFailed && quantity > CurrentStock)
                return $"Exceeds stock ({CurrentStock:N3}).";

            return null;
        }

        private string GetReasonError() => SelectedReason == null ? "Select a reason." : null;

        private string GetRemarkError()
        {
            if (string.IsNullOrWhiteSpace(Remark))
                return SelectedReason == StockAdjustmentReasons.Other ? "Remark is required for Other." : null;

            if (Remark.Trim().Length > RemarkMaxLength)
                return $"Remark is too long (max {RemarkMaxLength} characters).";

            return Regex.IsMatch(Remark, @"^[-a-zA-Z0-9""%,.&/()\s+\[\]\\]+$") ? null : "Cannot contain this character.";
        }

        private (string Field, string Message) GetAddBlocker()
        {
            if (SelectedLocation == null)
                return (null, "Select a location.");

            var message = GetProductError();
            if (message != null)
                return (nameof(SelectedProduct), message);
            if (IsStockLoading)
                return (null, "Loading current stock...");
            if (_stockLoadFailed)
                return (null, "Current stock could not be loaded. Select the product again.");
            if ((message = GetQuantityError()) != null)
                return (nameof(AdjustmentQuantity), message);
            if ((message = GetReasonError()) != null)
                return (nameof(SelectedReason), message);
            if ((message = GetRemarkError()) != null)
                return (nameof(Remark), message);

            return (null, null);
        }

        private void UpdateEntryState()
        {
            ShowError(nameof(SelectedProduct), GetProductError(), _productTouched);
            ShowError(nameof(AdjustmentQuantity), GetQuantityError(), _quantityTouched);
            ShowError(nameof(SelectedReason), GetReasonError(), _reasonTouched);
            ShowError(nameof(Remark), GetRemarkError(), _remarkTouched);
            OnPropertyChanged(nameof(AddBlockedReason));
            RefreshCommands();
        }

        private void ShowError(string propertyName, string message, bool touched)
        {
            ClearErrors(propertyName);
            if (message != null && (touched || _addAttempted))
                AddError(propertyName, message);
        }

        private void SetEditingLine(StockAdjustmentLine line)
        {
            _editingLine = line;
            OnPropertyChanged(nameof(IsEditing));
        }

        private void ClearItemEntry()
        {
            SetEditingLine(null);
            SelectedProduct = null;
            AdjustmentQuantity = string.Empty;
            SelectedReason = null;
            Remark = string.Empty;
            SelectedAddOrDeduct = DefaultAction;
            _productTouched = _quantityTouched = _reasonTouched = _remarkTouched = _addAttempted = false;
            UpdateEntryState();
        }

        private void ClearAll()
        {
            StockAdjustmentLines.Clear();
            Note = string.Empty;
            OnPropertyChanged(nameof(AdjustDate));
            ClearItemEntry();
            ClearAllErrors();
            RefreshCommands();
        }

        private void RefreshCommands()
        {
            (AddLineCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (RemoveLineCommand as RelayCommand<StockAdjustmentLine>)?.RaiseCanExecuteChanged();
            (CancelEditCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (ClearCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (RefreshCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            (SearchCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            SaveCommand?.RaiseCanExecuteChanged();
        }

        private async Task SearchAdjustmentHistoryAsync(bool manageBusy = true)
        {
            if (SearchDateTo.Date < SearchDateFrom.Date)
            {
                MessageBox.Show("To Date cannot be earlier than From Date.", "Adjustment History", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                if (manageBusy) IsBusy = true;

                var items = await _stockAdjustmentRepository.GetHistoryAsync(
                    SearchDateFrom,
                    SearchDateTo,
                    HistoryLocationId);

                AdjustmentHistory.Clear();
                foreach (var item in items)
                {
                    GroupLines(item);
                    AdjustmentHistory.Add(item);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading stock adjustment history: {ex.Message}", "Adjustment History", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (manageBusy) IsBusy = false;
            }
        }

        /// <summary>One REDUCE can be saved as a line per batch, so show one row per product and reason.</summary>
        private void GroupLines(StockAdjustmentHeaderDto header)
        {
            var grouped = header.Lines
                .GroupBy(x => new { x.ProductId, x.Reason })
                .Select(group =>
                {
                    var first = group.First();
                    var quantity = group.Sum(x => x.Quantity);
                    var total = group.Sum(x => x.Total);
                    var sameCost = group.All(x => x.UnitCost == first.UnitCost);

                    return new StockAdjustmentLineDto
                    {
                        Id = first.Id,
                        StockAdjustmentId = first.StockAdjustmentId,
                        ProductId = first.ProductId,
                        ProductName = first.ProductName,
                        Reason = first.Reason,
                        Quantity = quantity,
                        Total = total,
                        UnitCost = sameCost || quantity == 0 ? first.UnitCost : Math.Abs(total / quantity),
                        Unit = Products.FirstOrDefault(x => x.ProductId == first.ProductId)?.UnitMeasureCode
                    };
                })
                .ToList();

            header.Lines.Clear();
            foreach (var line in grouped)
            {
                header.Lines.Add(line);
            }
        }

        private void ValidateNote()
        {
            ClearErrors(nameof(Note));

            if (!string.IsNullOrWhiteSpace(Note)
                && !Regex.IsMatch(Note, @"^[-a-zA-Z0-9""%,.&/()\s+\[\]\\]+$"))
            {
                AddError(nameof(Note), "Cannot contain this character.");
            }
        }
    }
}
