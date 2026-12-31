using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using CrystalDecisions.Shared;
using Microsoft.Win32;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Sales;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using CustomerLoyaltyListReport = PointOfSale.UI.Reports.CustomerLoyaltyList;

namespace PointOfSale.UI.ViewModels.Sales
{
    public class CustomerViewModel : BaseViewModel
    {
        private readonly ICustomerRepository _customerRepository;
        private readonly IUserSessionService _userSessionService;
        private readonly IExcelService _excelService;
        private readonly ICollectionView _customerListView;
        // The customer loaded in the form. Kept apart from the grid selection so that
        // refresh or search cannot turn an update into a new customer.
        private Customer _editingCustomer;

        public CustomerViewModel(ICustomerRepository customerRepository, IUserSessionService userSessionService,
            IExcelService excelService = null)
        {
            _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));

            _excelService = excelService;

            _customerListView = CollectionViewSource.GetDefaultView(CustomerList);
            _customerListView.Filter = FilterCustomer;

            // Initialize command
            SaveCustomerCommand = new AsyncRelayCommand(async _ => await SaveCustomerAsync(), _ => CanSaveCustomer);
            LoadCustomerCommand = new AsyncRelayCommand(async _ => await LoadCustomerAsync());
            NewCustomerCommand = new RelayCommand(_ => CreateNewCustomer());
            ExportExcelCommand = new AsyncRelayCommand(async _ => await ExportExcelAsync(), _ => CanExport);
            ExportPdfCommand = new AsyncRelayCommand(async _ => await ExportPdfAsync(), _ => CanExport);

            _ = LoadCustomerAsync();
        }

        #region Properties
        public ObservableCollection<Customer> CustomerList { get; } = new ObservableCollection<Customer>();

        private string _searchQuery;
        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                if (SetProperty(ref _searchQuery, value))
                    _customerListView.Refresh();
            }
        }

        public Customer _selectedCustomer;
        public Customer SelectedCustomer
        {
            get => _selectedCustomer;
            set
            {
                if (SetProperty(ref _selectedCustomer, value))
                {
                    // A null selection (refresh, search) leaves the form as it is
                    if (value != null)
                        LoadIntoForm(value);
                }
            }
        }

        public string SaveButtonText => IsEditing ? "Update" : "Save";

        public bool _isEditing;
        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                SetProperty(ref _isEditing, value);
                OnPropertyChanged(nameof(SaveButtonText));
            }
        }

        private int _customerId;
        public int CustomerId
        {
            get => _customerId;
            set => SetProperty(ref _customerId, value);
        }

        private string _customerName;
        public string CustomerName
        {
            get => _customerName;
            set
            {
                SetProperty(ref _customerName, value);
                ValidateCustomerName();
                RaiseCanExecuteChanged();
            }
        }

        private string _contactNumber;
        public string ContactNumber
        {
            get => _contactNumber;
            set
            {
                SetProperty(ref _contactNumber, value);
                ValidateContactNumber();
                RaiseCanExecuteChanged();
            }
        }

        private string _billingAddress;
        public string BillingAddress
        {
            get => _billingAddress;
            set
            {
                SetProperty(ref _billingAddress, value);
                RaiseCanExecuteChanged();
            }
        }

        private bool _isTaxRegistered;
        public bool IsTaxRegistered
        {
            get => _isTaxRegistered;
            set
            {
                if (SetProperty(ref _isTaxRegistered, value))
                {
                    if (!value)
                        TaxRegistrationNumber = string.Empty;

                    RaiseCanExecuteChanged();
                }
            }
        }

        private string _taxRegistrationNumber;
        public string TaxRegistrationNumber
        {
            get => _taxRegistrationNumber;
            set
            {
                SetProperty(ref _taxRegistrationNumber, value);
                RaiseCanExecuteChanged();
            }
        }

        private bool _isActive = true;
        public bool IsActive
        {
            get => _isActive;
            set
            {
                SetProperty(ref _isActive, value);
                RaiseCanExecuteChanged();
            }
        }

        public bool CanSaveCustomer => !HasErrors &&
            !string.IsNullOrWhiteSpace(CustomerName) &&
            !string.IsNullOrWhiteSpace(ContactNumber);
        #endregion

        #region Command
        public ICommand SaveCustomerCommand { get; }
        public ICommand LoadCustomerCommand { get; }
        public ICommand NewCustomerCommand { get; }
        public ICommand ExportExcelCommand { get; }
        public ICommand ExportPdfCommand { get; }
        // The POS "add customer" popup is built without the Excel service and has no export buttons
        public bool CanExport => _excelService != null;
        #endregion

        #region Form Helpers
        private void CreateNewCustomer()
        {
            SelectedCustomer = null;
            _editingCustomer = null;
            IsEditing = false;

            CustomerId = 0;
            CustomerName = string.Empty;
            ContactNumber = string.Empty;
            BillingAddress = string.Empty;
            IsTaxRegistered = false;
            TaxRegistrationNumber = string.Empty;
            IsActive = true;

            ClearAllErrors();

            RaiseCanExecuteChanged();
        }
        private void LoadIntoForm(Customer customer)
        {
            _editingCustomer = customer;
            IsEditing = true;

            CustomerId = customer.Id;
            CustomerName = customer.CustomerName;
            ContactNumber = customer.ContactNumber;
            BillingAddress = customer.BillingAddress;
            IsTaxRegistered = customer.IsTaxRegistered;
            TaxRegistrationNumber = customer.IsTaxRegistered
                ? customer.TaxRegistrationNumber
                : string.Empty;
            IsActive = customer.IsActive;

            RaiseCanExecuteChanged();
        }
        private void RaiseCanExecuteChanged()
        {
            (SaveCustomerCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
        #endregion

        #region Method
        private async Task LoadCustomerAsync()
        {
            try
            {
                CustomerList.Clear();
                var customers = await _customerRepository.GetAllAsync();

                foreach (var customer in customers)
                    CustomerList.Add(customer);

                _customerListView.Refresh();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Failed to load customer: {ex.Message}";
            }

        }
        private bool FilterCustomer(object item)
        {
            if (!(item is Customer customer))
                return false;

            var query = (SearchQuery ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(query))
                return true;

            return Contains(customer.CustomerName, query) ||
                   Contains(customer.ContactNumber, query);
        }

        private static bool Contains(string value, string query)
        {
            return !string.IsNullOrWhiteSpace(value) &&
                   value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string NormalizeOptional(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private async Task SaveCustomerAsync()
        {
            var currentWindow = Application.Current.Windows.OfType<Window>().SingleOrDefault(w => w.IsActive);

            ValidateAll();

            if (HasErrors)
            {
                // Get the specific errors to see WHY it failed
                var errors = string.Join("\n", GetErrors(nameof(CustomerName)).Cast<string>()
                             .Concat(GetErrors(nameof(ContactNumber)).Cast<string>()));

                MessageBox.Show($"Please fix the following errors:\n{errors}", "Validation Failed");
                return;
            }

            try
            {
                if (_editingCustomer != null)
                {
                    var customer = new Customer
                    {
                        Id = _editingCustomer.Id,
                        CustomerName = CustomerName,
                        ContactNumber = ContactNumber,
                        BillingAddress = NormalizeOptional(BillingAddress),
                        IsTaxRegistered = IsTaxRegistered,
                        TaxRegistrationNumber = IsTaxRegistered
                            ? TaxRegistrationNumber
                            : string.Empty,
                        CreditLimit = _editingCustomer.CreditLimit,
                        IsActive = IsActive,
                        CreatedBy = _editingCustomer.CreatedBy,
                        UpdatedBy = _userSessionService.CurrentUser.UserId,
                    };

                    await _customerRepository.UpdateAsync(customer);
                    MessageBox.Show("Customer updated successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);

                    if (currentWindow != null && currentWindow.IsActive)
                    {
                        try
                        {
                            if (currentWindow.ShowActivated && currentWindow.WindowState != WindowState.Minimized)
                                currentWindow.DialogResult = true;
                        }
                        catch
                        {
                            // Ignore if not a dialog
                        }
                    }
                }
                else
                {
                    var newCustomer = new Customer
                    {
                        CustomerName = CustomerName,
                        ContactNumber = ContactNumber,
                        BillingAddress = NormalizeOptional(BillingAddress),
                        IsTaxRegistered = IsTaxRegistered,
                        TaxRegistrationNumber = IsTaxRegistered
                            ? TaxRegistrationNumber
                            : string.Empty,
                        CreditLimit = 0,
                        IsActive = IsActive,
                        CreatedBy = _userSessionService.CurrentUser.UserId,
                    };
                    await _customerRepository.CreateAsync(newCustomer);
                    MessageBox.Show("Customer saved successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);

                    if (currentWindow != null && currentWindow.IsActive)
                    {
                        try
                        {
                            if (currentWindow.ShowActivated && currentWindow.WindowState != WindowState.Minimized)
                                currentWindow.DialogResult = true;
                        }
                        catch
                        {
                            // Ignore if not a dialog
                        }
                    }
                }

                await LoadCustomerAsync();
                CreateNewCustomer();
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving customer: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        #endregion

        #region Export
        private async Task ExportExcelAsync()
        {
            var path = AskExportPath("Excel Files (*.xlsx)|*.xlsx", "xlsx", "Export Customer Loyalty List to Excel");
            if (path == null)
                return;

            try
            {
                // Always the full list from the database, never the filtered grid
                var data = await _customerRepository.GetLoyaltyListAsync();
                var printedInfo = BuildPrintedInfo(DateTime.Now);
                await Task.Run(() => _excelService.ExportCustomerLoyaltyList(data, printedInfo, path));
                OfferToOpen(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error exporting customer loyalty list: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task ExportPdfAsync()
        {
            var path = AskExportPath("PDF Files (*.pdf)|*.pdf", "pdf", "Export Customer Loyalty List to PDF");
            if (path == null)
                return;

            try
            {
                var data = await _customerRepository.GetLoyaltyListAsync();
                var printedInfo = BuildPrintedInfo(DateTime.Now);
                await Task.Run(() => ExportLoyaltyListPdf(data, printedInfo, path));
                OfferToOpen(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error exporting customer loyalty list: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static void ExportLoyaltyListPdf(DataTable data, string printedInfo, string path)
        {
            using (var report = new CustomerLoyaltyListReport())
            {
                report.SetDataSource(data);
                // Crystal formula string literal: a quote is escaped by doubling it
                report.DataDefinition.FormulaFields["PrintedInfo"].Text = "\"" + printedInfo.Replace("\"", "\"\"") + "\"";
                report.ExportToDisk(ExportFormatType.PortableDocFormat, path);
            }
        }

        private string BuildPrintedInfo(DateTime printedAt)
        {
            var user = _userSessionService.CurrentUser;
            var name = string.IsNullOrWhiteSpace(user?.FullName) ? user?.Username : user.FullName;
            return string.Format(CultureInfo.InvariantCulture, "Printed: {0:dd/MM/yyyy HH:mm}  |  Printed by: {1}", printedAt, name);
        }

        private static string AskExportPath(string filter, string extension, string title)
        {
            var dialog = new SaveFileDialog
            {
                Filter = filter,
                Title = title,
                FileName = $"CustomerLoyaltyList_{DateTime.Now:yyyyMMdd}.{extension}"
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        private static void OfferToOpen(string path)
        {
            if (MessageBox.Show("Report saved. Open now?", "Success", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        #endregion

        #region Validation
        private void ValidateAll()
        {
            ValidateCustomerName();
            ValidateContactNumber();
        }
        private void ValidateCustomerName()
        {
            ClearErrors(nameof(CustomerName));
            if (string.IsNullOrWhiteSpace(CustomerName))
                AddError(nameof(CustomerName), "Customer name is required.");
            else if (!Regex.IsMatch(CustomerName, @"^[a-zA-Z\s\-\'\.]+$"))
            {
                AddError(nameof(CustomerName), "Invalid characters in name.");
            }
        }
        private void ValidateContactNumber()
        {
            ClearErrors(nameof(ContactNumber));
            if (string.IsNullOrWhiteSpace(ContactNumber))
                AddError(nameof(ContactNumber), "Contact number is required.");
            else if (!Regex.IsMatch(ContactNumber, @"^\d+$"))
            {
                AddError(nameof(ContactNumber), "Contact number must contain digits only.");
            }
            else if (ContactNumber.Length != 10)
            {
                AddError(nameof(ContactNumber), "Contact number must be 10 digits long.");
            }
        }
        #endregion

    }
}
