using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Inventory;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Inventory;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Views.Inventory.Dialogs;

namespace PointOfSale.UI.ViewModels.Inventory
{
    public class ProvisioningViewModel : BaseViewModel
    {
        private readonly IInventoryRepository _inventoryRepository;
        private readonly IProductRepository _productRepository;
        private readonly IUnitMeasureRepository _unitMeasureRepository;
        private readonly IUOMConversionService _uomConversionService;
        private readonly IUserSessionService _userSessionService;
        private readonly IStockAdjustmentRepository _stockAdjustmentRepository;

        private int _availabilityRequestVersion;
        private decimal _selectedProductAvailableQuantity;
        private Location _selectedLocation;
        private Product _selectedInputProduct;
        private ProductUnitMeasureOption _selectedUOM;
        private long? _selectedInputBatchId;
        private decimal _inputQty;
        private decimal _inputUnitCost;
        private decimal _totalInputCost;
        private decimal _totalAllocationPercentage;
        private ProvisioningOutputModel _selectedOutputLine;
        private DateTime _filterFromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private DateTime _filterToDate = DateTime.Today;
        private string _yieldReportStatus;
        private List<ProvisioningInputBatch> _inputBatches = new List<ProvisioningInputBatch>();
        private string _validationMessage;
        private string _weightLossText;
        private string _yieldText;
        private string _inputQtyText;
        private string _inputOutputText;
        private string _allocatedText;
        private string _costPerUnitLabel;
        private string _stockText;
        private string _stockAfterText;
        private string _locationError;
        private string _productError;
        private string _quantityError;
        private string _shareError;
        private bool _isSaving;
        private decimal _inputBaseQty;
        private decimal _totalUsableBaseQty;
        private bool _weightsComparable = true;

        public ProvisioningViewModel(
            IInventoryRepository inventoryRepository,
            IProductRepository productRepository,
            IUnitMeasureRepository unitMeasureRepository,
            IUOMConversionService uomConversionService,
            IUserSessionService userSessionService,
            IStockAdjustmentRepository stockAdjustmentRepository)
        {
            _stockAdjustmentRepository = stockAdjustmentRepository ?? throw new ArgumentNullException(nameof(stockAdjustmentRepository));
            _inventoryRepository = inventoryRepository ?? throw new ArgumentNullException(nameof(inventoryRepository));
            _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
            _unitMeasureRepository = unitMeasureRepository ?? throw new ArgumentNullException(nameof(unitMeasureRepository));
            _uomConversionService = uomConversionService ?? throw new ArgumentNullException(nameof(uomConversionService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));

            SelectedBranchId = _userSessionService.BranchId;
            Locations = new ObservableCollection<Location>();
            Products = new ObservableCollection<Product>();
            Units = new ObservableCollection<UnitMeasure>();
            AllowedUOMs = new ObservableCollection<ProductUnitMeasureOption>();
            OutputLines = new ObservableCollection<ProvisioningOutputModel>();
            YieldReportData = new ObservableCollection<ProvisioningYieldModel>();
            OutputLines.CollectionChanged += OutputLinesCollectionChanged;

            AddOutputLineCommand = new RelayCommand(_ => AddOutputLine());
            RemoveOutputLineCommand = new RelayCommand(line => RemoveOutputLine(line as ProvisioningOutputModel));
            ClearCommand = new RelayCommand(_ => Clear());
            ProcessProvisioningCommand = new AsyncRelayCommand(async _ => await ProcessProvisioningAsync(), _ => CanProcessProvisioning());
            LoadYieldReportCommand = new AsyncRelayCommand(async _ => await LoadYieldReportAsync(), _ => SelectedLocation != null && SelectedLocation.Id > 0);

            Recalculate();
            _ = LoadDependenciesAsync();
        }

        public ObservableCollection<Location> Locations { get; private set; }
        public ObservableCollection<Product> Products { get; private set; }
        public ObservableCollection<UnitMeasure> Units { get; private set; }
        public ObservableCollection<ProductUnitMeasureOption> AllowedUOMs { get; private set; }
        public ObservableCollection<ProvisioningOutputModel> OutputLines { get; private set; }
        public ObservableCollection<ProvisioningYieldModel> YieldReportData { get; private set; }

        public RelayCommand AddOutputLineCommand { get; }
        public RelayCommand RemoveOutputLineCommand { get; }
        public RelayCommand ClearCommand { get; }
        public AsyncRelayCommand ProcessProvisioningCommand { get; }
        public ICommand LoadYieldReportCommand { get; }

        public int SelectedBranchId { get; set; }

        public int SelectedLocationId { get; set; }

        public Location SelectedLocation
        {
            get => _selectedLocation;
            set
            {
                if (SetProperty(ref _selectedLocation, value))
                {
                    SelectedLocationId = value?.Id ?? 0;
                    OnPropertyChanged(nameof(SelectedLocationId));
                    _ = RefreshSelectedProductAvailableQuantityAsync();
                    RaiseCommandStates();
                }
            }
        }

        /// <summary>
        /// Available stock (base unit) of the selected input product in the selected location,
        /// read from Inventory.LocationStock.
        /// </summary>
        public decimal SelectedProductAvailableQuantity
        {
            get => _selectedProductAvailableQuantity;
            private set => SetProperty(ref _selectedProductAvailableQuantity, value);
        }

        public DateTime FilterFromDate
        {
            get => _filterFromDate;
            set => SetProperty(ref _filterFromDate, value);
        }

        public DateTime FilterToDate
        {
            get => _filterToDate;
            set => SetProperty(ref _filterToDate, value);
        }

        public string YieldReportStatus
        {
            get => _yieldReportStatus;
            private set => SetProperty(ref _yieldReportStatus, value);
        }

        public Product SelectedInputProduct
        {
            get => _selectedInputProduct;
            set
            {
                if (SetProperty(ref _selectedInputProduct, value))
                {
                    if (value != null)
                    {
                        _ = LoadAllowedUOMsAsync(value.ProductId);
                    }
                    else
                    {
                        AllowedUOMs.Clear();
                        SelectedUOM = null;
                    }

                    CalculateTotalInputCost();
                    _ = RefreshSelectedProductAvailableQuantityAsync();

                    RaiseCommandStates();
                }
            }
        }

        public ProductUnitMeasureOption SelectedUOM
        {
            get => _selectedUOM;
            set
            {
                if (SetProperty(ref _selectedUOM, value))
                {
                    CalculateTotalInputCost();
                    RaiseCommandStates();
                }
            }
        }

        public ProductUnitMeasureOption SelectedInputUnit
        {
            get => SelectedUOM;
            set => SelectedUOM = value;
        }

        public long? SelectedInputBatchId
        {
            get => _selectedInputBatchId;
            set
            {
                if (SetProperty(ref _selectedInputBatchId, value))
                {
                    RaiseCommandStates();
                }
            }
        }

        /// <summary>Input quantity as typed.</summary>
        public string InputQtyText
        {
            get => _inputQtyText;
            set
            {
                if (SetProperty(ref _inputQtyText, value))
                {
                    _inputQty = ProvisioningOutputModel.Parse(value) ?? 0m;
                    CalculateTotalInputCost();
                    RaiseCommandStates();
                }
            }
        }

        public decimal InputQty => _inputQty;

        public decimal InputUnitCost
        {
            get => _inputUnitCost;
            set
            {
                if (SetProperty(ref _inputUnitCost, value))
                {
                    RaiseCommandStates();
                }
            }
        }

        public decimal TotalInputCost
        {
            get => _totalInputCost;
            private set => SetProperty(ref _totalInputCost, value);
        }

        public decimal TotalAllocationPercentage
        {
            get => _totalAllocationPercentage;
            private set => SetProperty(ref _totalAllocationPercentage, value);
        }

        /// <summary>First rule that blocks processing; empty when the entry is valid.</summary>
        public string ValidationMessage
        {
            get => _validationMessage;
            private set => SetProperty(ref _validationMessage, value);
        }

        public string LocationError { get => _locationError; private set => SetProperty(ref _locationError, value); }
        public string ProductError { get => _productError; private set => SetProperty(ref _productError, value); }
        public string QuantityError { get => _quantityError; private set => SetProperty(ref _quantityError, value); }
        public string ShareError { get => _shareError; private set => SetProperty(ref _shareError, value); }

        public string CostPerUnitLabel { get => _costPerUnitLabel; private set => SetProperty(ref _costPerUnitLabel, value); }
        public string StockText { get => _stockText; private set => SetProperty(ref _stockText, value); }
        public string StockAfterText { get => _stockAfterText; private set => SetProperty(ref _stockAfterText, value); }
        public string InputOutputText { get => _inputOutputText; private set => SetProperty(ref _inputOutputText, value); }
        public string YieldText { get => _yieldText; private set => SetProperty(ref _yieldText, value); }
        public string WeightLossText { get => _weightLossText; private set => SetProperty(ref _weightLossText, value); }
        public string AllocatedText { get => _allocatedText; private set => SetProperty(ref _allocatedText, value); }

        public bool IsSaving
        {
            get => _isSaving;
            private set
            {
                if (SetProperty(ref _isSaving, value))
                {
                    ProcessProvisioningCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public ProvisioningOutputModel SelectedOutputLine
        {
            get => _selectedOutputLine;
            set
            {
                if (SetProperty(ref _selectedOutputLine, value))
                {
                    RemoveOutputLineCommand.RaiseCanExecuteChanged();
                }
            }
        }

        private async Task LoadDependenciesAsync()
        {
            try
            {
                var locations = await _inventoryRepository.GetLocationsByBranchAsync(SelectedBranchId);
                Locations = new ObservableCollection<Location>(locations);
                OnPropertyChanged(nameof(Locations));
                SelectedLocation = Locations.FirstOrDefault(x => string.Equals(x.Name, "KITCHEN", StringComparison.OrdinalIgnoreCase))
                    ?? Locations.FirstOrDefault();

                var products = await _productRepository.GetAllAsync();
                Products = new ObservableCollection<Product>(products);
                OnPropertyChanged(nameof(Products));

                var units = await _unitMeasureRepository.GetAllAsync();
                Units = new ObservableCollection<UnitMeasure>(units);
                OnPropertyChanged(nameof(Units));
            }
            catch (Exception ex)
            {
                ErrorMessage = "Failed to load provisioning dependencies: " + ex.Message;
            }
        }

        private async Task LoadAllowedUOMsAsync(int productId)
        {
            try
            {
                AllowedUOMs.Clear();

                var units = await _uomConversionService.GetDistinctUOMsForProductAsync(productId);
                foreach (var unit in units)
                {
                    AllowedUOMs.Add(unit);
                }

                SelectedUOM = AllowedUOMs.FirstOrDefault(unit => unit.IsBaseUnit) ?? AllowedUOMs.FirstOrDefault();
            }
            catch (Exception ex)
            {
                SelectedUOM = null;
                ErrorMessage = "Failed to load product UOMs: " + ex.Message;
            }
        }

        private void AddOutputLine()
        {
            var line = new ProvisioningOutputModel();
            OutputLines.Add(line);
            SelectedOutputLine = line;
        }

        private void RemoveOutputLine(ProvisioningOutputModel line)
        {
            line = line ?? SelectedOutputLine;
            if (line != null)
            {
                OutputLines.Remove(line);
            }
        }

        private void Clear()
        {
            var hasInput = SelectedInputProduct != null || !string.IsNullOrWhiteSpace(InputQtyText) || OutputLines.Any();
            if (IsSaving || hasInput && MessageBox.Show(
                    "Discard this entry?", "Clear Provisioning",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            ResetForm();
        }

        private async Task ProcessProvisioningAsync()
        {
            if (IsSaving)
            {
                return;
            }

            IsSaving = true;
            try
            {
                // Show the dialog with current stock and cost, not what was loaded earlier.
                await RefreshSelectedProductAvailableQuantityAsync();

                if (!string.IsNullOrEmpty(ValidationMessage))
                {
                    ShowErrorMessage(ValidationMessage);
                    return;
                }

                var weightGain = _weightsComparable && _totalUsableBaseQty > _inputBaseQty;
                var dialog = new ProvisioningConfirmWindow
                {
                    DataContext = BuildReview(weightGain),
                    Owner = Application.Current.MainWindow
                };

                if (dialog.ShowDialog() != true)
                {
                    return;
                }

                await _inventoryRepository.ProcessItemProvisioningAsync(
                    SelectedBranchId,
                    SelectedLocationId,
                    SelectedInputProduct.ProductId,
                    SelectedUOM.UnitMeasureId,
                    SelectedInputBatchId,
                    InputQty,
                    InputUnitCost,
                    _userSessionService.UserId,
                    OutputLines.ToList(),
                    weightGain);

                ResetForm();
                MessageBox.Show("Item provisioning processed successfully.", "Provisioning", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                // Entered data is kept so the user can correct it and retry.
                MessageBox.Show(ex.Message, "Provisioning", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsSaving = false;
            }
        }

        private ProvisioningReview BuildReview(bool weightGain)
        {
            var warnings = new List<string>();
            if (weightGain)
            {
                warnings.Add("Output weighs more than the input. Check the quantities before confirming.");
            }

            warnings.AddRange(OutputLines
                .Where(line => line.OutputQty < 1m && line.AllowedUOMs.Any(unit => unit.UnitMeasureId == line.OutputUnitId && IsGram(unit)))
                .Select(line => $"{line.ProductName}: {line.OutputQty:0.###} g is very small. Did you mean {line.OutputQty * 1000m:0.###} g?"));

            return new ProvisioningReview
            {
                InputText = $"{SelectedInputProduct.ProductName}: {InputQty:N3} {SelectedUOM.Code?.Trim()} from {SelectedLocation.Name}",
                InputCostText = $"Rs. {TotalInputCost:N2}",
                Lines = OutputLines.Select(line => new ProvisioningReviewLine
                {
                    Product = line.IsWastage ? line.ProductName + " (waste)" : line.ProductName,
                    Quantity = $"{line.OutputQty:N3} {line.AllowedUOMs.FirstOrDefault(x => x.UnitMeasureId == line.OutputUnitId)?.Code?.Trim()}",
                    Cost = $"Rs. {line.CostText}"
                }).ToList(),
                WeightLossText = WeightLossText,
                Warnings = string.Join(Environment.NewLine, warnings)
            };
        }

        private static bool IsGram(ProductUnitMeasureOption unit)
        {
            return string.Equals(unit.Code?.Trim(), "g", StringComparison.OrdinalIgnoreCase)
                || string.Equals(unit.UnitMeasureName?.Trim(), "GRAM", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsKilogram(ProductUnitMeasureOption unit)
        {
            return string.Equals(unit.Code?.Trim(), "kg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(unit.UnitMeasureName?.Trim(), "KILOGRAM", StringComparison.OrdinalIgnoreCase);
        }

        private async Task RefreshSelectedProductAvailableQuantityAsync()
        {
            var requestVersion = ++_availabilityRequestVersion;
            var productId = SelectedInputProduct?.ProductId ?? 0;

            // Drop the previous product's / location's batches so their cost is never shown for this one.
            _inputBatches = new List<ProvisioningInputBatch>();
            CalculateTotalInputCost();

            if (SelectedLocationId <= 0 || productId <= 0)
            {
                SelectedProductAvailableQuantity = 0m;
                RaiseCommandStates();
                return;
            }

            try
            {
                // Shared SP: [Inventory].[uspGetAvailableQuantityByProduct] (same one Batch Production uses)
                var quantities = await _stockAdjustmentRepository.GetAvailableQty(SelectedLocationId, productId);
                var batches = await _inventoryRepository.GetProvisioningInputBatchesAsync(SelectedLocationId, productId);
                if (requestVersion == _availabilityRequestVersion)
                {
                    SelectedProductAvailableQuantity = quantities.FirstOrDefault()?.Quantity ?? 0m;
                    _inputBatches = batches;
                    CalculateTotalInputCost();
                    RaiseCommandStates();
                }
            }
            catch (Exception ex)
            {
                if (requestVersion == _availabilityRequestVersion)
                {
                    SelectedProductAvailableQuantity = 0m;
                    ErrorMessage = "Failed to load available stock: " + ex.Message;
                    RaiseCommandStates();
                }
            }
        }

        private void ShowErrorMessage(string message)
        {
            ErrorMessage = message;
            MessageBox.Show(message, "Provisioning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private async Task LoadYieldReportAsync()
        {
            if (SelectedLocation == null || SelectedLocation.Id <= 0)
            {
                MessageBox.Show("Please select a location before loading yield analysis.", "Yield Analysis", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (FilterFromDate.Date > FilterToDate.Date)
            {
                MessageBox.Show("From Date cannot be after To Date.", "Yield Analysis", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                ErrorMessage = string.Empty;
                YieldReportStatus = "Loading yield report...";

                var fromDate = FilterFromDate.Date;
                var toDate = FilterToDate.Date.AddDays(1).AddTicks(-1);

                var data = await _inventoryRepository.GetProvisioningYieldReportAsync(
                    SelectedLocation.Id,
                    fromDate,
                    toDate);

                YieldReportData.Clear();
                foreach (var item in data)
                {
                    item.ConfigureDetailLoader(
                        async provisionNumber => await _inventoryRepository.GetProvisioningYieldDetailsAsync(provisionNumber),
                        ex => MessageBox.Show(ex.Message, "Yield Analysis Details", MessageBoxButton.OK, MessageBoxImage.Error));

                    YieldReportData.Add(item);
                }

                YieldReportStatus = $"{YieldReportData.Count} row(s) loaded for {SelectedLocation.Name} ({fromDate:yyyy-MM-dd HH:mm:ss} to {toDate:yyyy-MM-dd HH:mm:ss}).";

                if (YieldReportData.Count == 0)
                {
                    MessageBox.Show(
                        $"No yield records found for LocationId {SelectedLocation.Id} ({SelectedLocation.Name}) between {fromDate:yyyy-MM-dd HH:mm:ss} and {toDate:yyyy-MM-dd HH:mm:ss}.",
                        "Yield Analysis",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                YieldReportStatus = "Failed to load yield report.";
                MessageBox.Show(ex.Message, "Yield Analysis", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool CanProcessProvisioning()
        {
            return !IsSaving && string.IsNullOrEmpty(ValidationMessage) && SelectedInputProduct != null && SelectedUOM != null;
        }

        private static decimal Round3(decimal value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

        private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private decimal ToBase(decimal quantity, ProductUnitMeasureOption unit)
        {
            return unit == null || unit.ConversionRate <= 0m ? 0m : CalculateBaseQuantity(quantity, unit.ConversionRate, unit.IsMultiply);
        }

        /// <summary>Recomputes every derived value and the validation messages.</summary>
        private void Recalculate()
        {
            _inputBaseQty = InputQty > 0m ? Round3(ToBase(InputQty, SelectedUOM)) : 0m;
            _totalUsableBaseQty = 0m;
            _weightsComparable = true;

            var inputBaseUnitId = SelectedInputProduct?.UnitMeasureId ?? 0;
            var inputBaseCode = AllowedUOMs.FirstOrDefault(x => x.IsBaseUnit)?.Code?.Trim();
            var unitCode = SelectedUOM?.Code?.Trim();
            var costs = AllocateCosts();

            for (var i = 0; i < OutputLines.Count; i++)
            {
                var line = OutputLines[i];
                var unit = line.AllowedUOMs.FirstOrDefault(x => x.UnitMeasureId == line.OutputUnitId);
                var baseUnit = line.AllowedUOMs.FirstOrDefault(x => x.IsBaseUnit);
                var baseQty = Round3(ToBase(line.OutputQty, unit));

                line.CostText = costs[i].ToString("N2");

                var kilograms = baseUnit == null ? 0m : IsGram(baseUnit) ? baseQty / 1000m : IsKilogram(baseUnit) ? baseQty : 0m;
                line.RatePerKgText = !line.IsWastage && kilograms > 0m ? (costs[i] / kilograms).ToString("N2") : "-";

                if (line.IsWastage || inputBaseUnitId <= 0 || baseUnit == null || baseQty <= 0m)
                {
                    continue;
                }

                if (baseUnit.UnitMeasureId == inputBaseUnitId)
                {
                    _totalUsableBaseQty += baseQty;
                    continue;
                }

                // Output is stocked in a different unit (e.g. GRAM) from the input (e.g. Kg).
                var inputFactor = ToBase(1m, line.AllowedUOMs.FirstOrDefault(x => x.UnitMeasureId == inputBaseUnitId));
                if (inputFactor <= 0m)
                {
                    _weightsComparable = false;
                    continue;
                }

                _totalUsableBaseQty += baseQty / inputFactor;
            }

            _totalUsableBaseQty = Round3(_totalUsableBaseQty);

            if (_weightsComparable && _inputBaseQty > 0m)
            {
                var loss = _inputBaseQty - _totalUsableBaseQty;
                InputOutputText = $"{_inputBaseQty:N3} \u2192 {_totalUsableBaseQty:N3} {inputBaseCode}";
                YieldText = $"{_totalUsableBaseQty / _inputBaseQty * 100m:N2}%";
                WeightLossText = $"{loss:N3} {inputBaseCode} ({loss / _inputBaseQty * 100m:N2}%)";
            }
            else
            {
                InputOutputText = YieldText = WeightLossText = "-";
            }

            AllocatedText = TotalAllocationPercentage.ToString("N2") + "%" + (TotalAllocationPercentage == 100m ? " \u2713" : string.Empty);
            CostPerUnitLabel = SelectedUOM == null ? "Cost per unit (Rs)" : $"Cost per {unitCode} (Rs)";

            var factor = ToBase(1m, SelectedUOM);
            if (SelectedInputProduct != null && factor > 0m)
            {
                StockText = $"In stock {SelectedProductAvailableQuantity / factor:N3} {unitCode}, after this ";
                StockAfterText = $"{(SelectedProductAvailableQuantity - _inputBaseQty) / factor:N3} {unitCode}";
            }
            else
            {
                StockText = StockAfterText = string.Empty;
            }

            Validate();
        }

        /// <summary>
        /// Line costs that add up exactly to the input cost: round down to cents, then give the
        /// remaining cents to the largest remainders.
        /// </summary>
        private decimal[] AllocateCosts()
        {
            var shares = OutputLines.Select(x => x.IsWastage ? 0m : x.CostAllocationPercentage).ToArray();
            var raw = shares.Select(share => TotalInputCost * share / 100m).ToArray();

            if (shares.Sum() != 100m || shares.Any(share => share < 0m))
            {
                return raw.Select(Money).ToArray();
            }

            var costs = raw.Select(x => Math.Floor(x * 100m) / 100m).ToArray();
            var cents = (int)((TotalInputCost - costs.Sum()) * 100m);
            foreach (var i in Enumerable.Range(0, raw.Length).OrderByDescending(i => raw[i] - costs[i]).Take(cents))
            {
                costs[i] += 0.01m;
            }

            return costs;
        }

        private void Validate()
        {
            var hasQtyText = !string.IsNullOrWhiteSpace(InputQtyText);
            var touched = SelectedInputProduct != null || hasQtyText || OutputLines.Any();

            var locationError = SelectedLocationId <= 0 ? "Select a location." : null;
            var productError = SelectedInputProduct == null ? "Select an input product." : null;

            string quantityError = null;
            if (SelectedInputProduct != null && SelectedUOM == null)
                quantityError = "Select a unit that has a conversion for this product.";
            else if (InputQty <= 0m)
                quantityError = "Enter an input quantity greater than zero.";
            else if (Math.Round(InputQty, 3) != InputQty)
                quantityError = "Use at most 3 decimals.";
            else if (SelectedUOM != null && _inputBaseQty <= 0m)
                quantityError = "Input quantity is too small.";
            else if (_inputBaseQty > SelectedProductAvailableQuantity)
                quantityError = "Quantity is more than the available stock.";

            string firstLineError = null;
            for (var i = 0; i < OutputLines.Count; i++)
            {
                var line = OutputLines[i];
                line.Error = GetLineError(line);
                if (firstLineError == null && line.Error != null)
                {
                    firstLineError = $"Output line {i + 1}: {line.Error}";
                }
            }

            var linesError = OutputLines.Any() ? null : "Add at least one output line.";
            var shareError = OutputLines.Any() && TotalAllocationPercentage != 100m ? "Cost share must total exactly 100.00%." : null;

            LocationError = locationError;
            ProductError = touched ? productError : null;
            QuantityError = touched ? quantityError : null;
            ShareError = shareError;

            ValidationMessage = locationError ?? productError ?? quantityError ?? linesError ?? firstLineError ?? shareError ?? string.Empty;
        }

        private string GetLineError(ProvisioningOutputModel line)
        {
            if (line.OutputProductId <= 0)
                return "Select a product.";

            var unit = line.AllowedUOMs.FirstOrDefault(x => x.UnitMeasureId == line.OutputUnitId);
            if (unit == null)
                return "Select a unit that has a conversion for this product.";

            if (OutputLines.Count(x => x.OutputProductId == line.OutputProductId) > 1)
                return "This product is listed more than once.";

            if (!line.IsWastage && line.OutputProductId == SelectedInputProduct?.ProductId)
                return "The input product cannot also be a usable output.";

            if (line.OutputQty <= 0m)
                return "Enter a quantity greater than zero.";

            if (Math.Round(line.OutputQty, 3) != line.OutputQty)
                return "Quantity can have at most 3 decimals.";

            if (Round3(ToBase(line.OutputQty, unit)) <= 0m)
                return "Quantity is too small.";

            if (!line.IsWastage && (ProvisioningOutputModel.Parse(line.ShareText) == null
                    || line.CostAllocationPercentage < 0m || line.CostAllocationPercentage > 100m
                    || Math.Round(line.CostAllocationPercentage, 2) != line.CostAllocationPercentage))
                return "Cost share must be 0 to 100, with at most 2 decimals.";

            return null;
        }

        private void OutputLinesCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (ProvisioningOutputModel line in e.OldItems)
                {
                    line.PropertyChanged -= OutputLinePropertyChanged;
                }
            }

            if (e.NewItems != null)
            {
                foreach (ProvisioningOutputModel line in e.NewItems)
                {
                    line.PropertyChanged += OutputLinePropertyChanged;
                    UpdateOutputLineDisplayNames(line);
                }
            }

            RecalculateAllocation();
            RaiseCommandStates();
        }

        private void OutputLinePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            var line = sender as ProvisioningOutputModel;
            if (e.PropertyName == nameof(ProvisioningOutputModel.CostText)
                || e.PropertyName == nameof(ProvisioningOutputModel.RatePerKgText)
                || e.PropertyName == nameof(ProvisioningOutputModel.Error))
            {
                return; // set by Recalculate itself
            }

            if (line != null && e.PropertyName == nameof(ProvisioningOutputModel.OutputProductId))
            {
                UpdateOutputLineDisplayNames(line);
                _ = LoadAllowedOutputUOMsAsync(line);
            }

            if (line != null && e.PropertyName == nameof(ProvisioningOutputModel.OutputUnitId))
            {
                UpdateOutputLineDisplayNames(line);
            }

            if (e.PropertyName == nameof(ProvisioningOutputModel.CostAllocationPercentage) || e.PropertyName == nameof(ProvisioningOutputModel.IsWastage))
            {
                RecalculateAllocation();
            }

            RaiseCommandStates();
        }

        private void UpdateOutputLineDisplayNames(ProvisioningOutputModel line)
        {
            var product = Products.FirstOrDefault(x => x.ProductId == line.OutputProductId);
            line.ProductName = product?.ProductName;

            var allowedUnit = line.AllowedUOMs.FirstOrDefault(x => x.UnitMeasureId == line.OutputUnitId);
            if (allowedUnit != null)
            {
                line.UnitName = allowedUnit.DisplayName;
                return;
            }

            var fallbackUnit = Units.FirstOrDefault(x => x.UnitMeasureId == line.OutputUnitId);
            line.UnitName = fallbackUnit?.UnitMeasureName;
        }

        private async Task LoadAllowedOutputUOMsAsync(ProvisioningOutputModel line)
        {
            if (line == null || line.OutputProductId <= 0)
            {
                return;
            }

            try
            {
                line.AllowedUOMs.Clear();

                var units = await _uomConversionService.GetDistinctUOMsForProductAsync(line.OutputProductId);
                foreach (var unit in units)
                {
                    line.AllowedUOMs.Add(unit);
                }

                var defaultUnit = line.AllowedUOMs.FirstOrDefault(unit => unit.IsBaseUnit)
                    ?? line.AllowedUOMs.FirstOrDefault();

                if (defaultUnit != null)
                {
                    line.OutputUnitId = defaultUnit.UnitMeasureId;
                    line.UnitName = defaultUnit.DisplayName;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = "Failed to load output UOMs: " + ex.Message;
            }
        }

        private void RecalculateAllocation()
        {
            TotalAllocationPercentage = Math.Round(OutputLines.Where(x => !x.IsWastage).Sum(x => x.CostAllocationPercentage), 2);
        }

        private void ResetForm()
        {
            SelectedInputProduct = null;
            SelectedUOM = null;
            AllowedUOMs.Clear();
            SelectedInputBatchId = null;
            InputQtyText = string.Empty;
            InputUnitCost = 0;
            OutputLines.Clear();
            RecalculateAllocation();
            RaiseCommandStates();
        }

        private void RaiseCommandStates()
        {
            Recalculate();
            ProcessProvisioningCommand.RaiseCanExecuteChanged();
            RemoveOutputLineCommand.RaiseCanExecuteChanged();
            (LoadYieldReportCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }

        private void CalculateTotalInputCost()
        {
            InputUnitCost = 0m;
            TotalInputCost = 0m;

            if (SelectedInputProduct == null || SelectedUOM == null || SelectedUOM.ConversionRate <= 0m)
            {
                return;
            }

            var batches = _inputBatches
                .Where(x => !SelectedInputBatchId.HasValue || SelectedInputBatchId.Value == 0 || x.BatchId == SelectedInputBatchId.Value)
                .ToList();

            var baseQty = InputQty > 0m
                ? Math.Round(CalculateBaseQuantity(InputQty, SelectedUOM.ConversionRate, SelectedUOM.IsMultiply), 3, MidpointRounding.AwayFromZero)
                : 0m;

            if (baseQty <= 0m)
            {
                // No quantity yet: show the cost of the next (oldest) batch.
                var nextCost = batches.FirstOrDefault()?.CostPrice ?? 0m;
                InputUnitCost = CalculateDisplayUnitCost(nextCost, SelectedUOM.ConversionRate, SelectedUOM.IsMultiply);
                return;
            }

            var remaining = baseQty;
            var totalCost = 0m;
            foreach (var batch in batches)
            {
                var take = Math.Min(remaining, batch.AvailableQuantity);
                totalCost += take * batch.CostPrice;
                remaining -= take;
                if (remaining <= 0m)
                {
                    break;
                }
            }

            if (remaining > 0m)
            {
                return; // Not enough stock: no meaningful cost.
            }

            TotalInputCost = Math.Round(totalCost, 2, MidpointRounding.AwayFromZero);
            InputUnitCost = Math.Round(TotalInputCost / InputQty, 2, MidpointRounding.AwayFromZero);
        }

        private static decimal CalculateBaseQuantity(decimal quantity, decimal conversionRate, bool isMultiply)
        {
            if (conversionRate <= 0m)
            {
                throw new InvalidOperationException("UOM conversion rate must be greater than zero.");
            }

            return isMultiply ? quantity * conversionRate : quantity / conversionRate;
        }

        private static decimal CalculateDisplayUnitCost(decimal baseCostPrice, decimal conversionRate, bool isMultiply)
        {
            if (conversionRate <= 0m)
            {
                return 0m;
            }

            var oneSelectedUnitInBase = CalculateBaseQuantity(1m, conversionRate, isMultiply);
            return Math.Round(baseCostPrice * oneSelectedUnitInBase, 2);
        }
    }
}
