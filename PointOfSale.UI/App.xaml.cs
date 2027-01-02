using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Extensions.DependencyInjection;
using PointOfSale.Core.Interfaces;
using PointOfSale.Core.Interfaces.Purchasing;
using PointOfSale.Core.Interfaces.Repositories.Accounts;
using PointOfSale.Core.Interfaces.Repositories.Inventory;
using PointOfSale.Core.Interfaces.Repositories.Purchasing;
using PointOfSale.Core.Interfaces.Repositories.Restaurant;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Interfaces.Repositories.System;
using PointOfSale.Core.Interfaces.Security;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Services;
using PointOfSale.Infrastructure;
using PointOfSale.Infrastructure.Repositories;
using PointOfSale.Infrastructure.Repositories.Accounts;
using PointOfSale.Infrastructure.Repositories.Inventory;
using PointOfSale.Infrastructure.Repositories.Purchasing;
using PointOfSale.Infrastructure.Repositories.Restaurant;
using PointOfSale.Infrastructure.Repositories.Sales;
using PointOfSale.Infrastructure.Repositories.Security;
using PointOfSale.Infrastructure.Repositories.System;
using PointOfSale.Infrastructure.Service;
using PointOfSale.UI.Services;
using PointOfSale.UI.ViewModels.Accounts;
using PointOfSale.UI.ViewModels.Inventory;
using PointOfSale.UI.ViewModels.Purchasing;
using PointOfSale.UI.ViewModels.Restaurant;
using PointOfSale.UI.ViewModels.Sales;
using PointOfSale.UI.ViewModels.Security;
using PointOfSale.UI.ViewModels.Settings;
using PointOfSale.UI.ViewModels.Shell;
using PointOfSale.UI.Views.Accounts;
using PointOfSale.UI.Views.Sales;
using PointOfSale.UI.Views.Sales.Dialogs;
using PointOfSale.UI.Views.Security;
using PointOfSale.UI.Views.Security.Dialogs;
using PointOfSale.UI.Views.Shell;

namespace PointOfSale.UI
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private readonly ServiceProvider _serviceProvider;

        public App()
        {
            ConfigureApplicationCulture();

            var services = new ServiceCollection();
            ConfigureServices(services);

            _serviceProvider = services.BuildServiceProvider();
            RuntimeConnectionProvider.Configure(_serviceProvider.GetRequiredService<IConnectionStringProvider>());
        }

        private void ConfigureServices(IServiceCollection services)
        {
            // Register Database 
            services.AddSingleton<IActiveDatabaseContext, ActiveDatabaseContext>();
            services.AddSingleton<DpapiConnectionProfileStore>();
            services.AddSingleton<IConnectionStringProvider, ConnectionStringProvider>();
            services.AddSingleton<IDatabaseProfileService, DatabaseProfileService>();
            services.AddSingleton<IDatabaseProfileConfigurationService, DatabaseProfileConfigurationService>();
            services.AddSingleton<IDatabaseSetupPrompt, DatabaseSetupPrompt>();
            services.AddTransient<DatabaseConnectionSetupViewModel>();
            services.AddSingleton<IR2CredentialStore, DpapiR2CredentialStore>();
            services.AddSingleton<ICloudStorageSetupPrompt, CloudStorageSetupPrompt>();
            services.AddTransient<CloudStorageSetupViewModel>();
            services.AddTransient<CloudStorageSettingsViewModel>();
            services.AddSingleton<DatabaseConnection>();
            services.AddSingleton<CentralAccountConnection>();

            // --- Register Repositories ---
            services.AddSingleton<IUserRepository, UserRepository>();
            services.AddSingleton<IRoleRepository, RoleRepository>();
            services.AddSingleton<ISupplierRepository, SupplierRepository>();

            services.AddSingleton<IBrandRepository, BrandRepository>();
            services.AddSingleton<IBatchProductionRepository, BatchProductionRepository>();
            services.AddSingleton<ICategoryRepository, CategoryRepository>();
            services.AddSingleton<IUnitMeasureRepository, UnitMeasureRepository>();
            services.AddSingleton<IProductRepository, ProductRepository>();
            services.AddSingleton<IProductBatchRepository, ProductBatchRepository>();
            services.AddSingleton<ISubRecipeRepository, SubRecipeRepository>();
            services.AddSingleton<IInventoryRepository, InventoryRepository>();
            services.AddSingleton<IInternalIssueRepository, InternalIssueRepository>();
            services.AddSingleton<IStockAdjustmentRepository, StockAdjustmentRepository>();
            services.AddSingleton<IGoodsReceiveNoteRepository, GoodsReceiveNoteRepository>();
            services.AddSingleton<IGoodsPurchaseNoteRepository, GoodsPurchaseNoteRepository>();
            services.AddSingleton<ISupplierReturnRepository, SupplierReturnRepository>();
            services.AddSingleton<ICustomerRepository, CustomerRepository>();
            services.AddSingleton<IGuideRepository, GuideRepository>();
            services.AddSingleton<IDashboardRepository, DashboardRepository>();
            services.AddSingleton<IDiscountRepository, DiscountRepository>();
            services.AddSingleton<IPromotionRepository, PromotionRepository>();
            services.AddSingleton<IBINMappingRepository, BINMappingRepository>();
            services.AddSingleton<IBankPromotionRepository, BankPromotionRepository>();
            services.AddTransient<PointOfSale.Core.Services.BankPromotionCheckoutService>();
            services.AddSingleton<IRegisterRepository, RegisterRepository>();
            services.AddSingleton<ISalesRepository, SalesRepository>();
            services.AddSingleton<ISalesReportRepository, SalesReportRepository>();
            services.AddSingleton<IAccountReportRepository, AccountReportRepository>();
            services.AddSingleton<ISalesReturnRepository, SalesReturnRepository>();
            services.AddSingleton<ISalesHoldRepository, SalesHoldRepository>();
            services.AddSingleton<ICashInOutRepository, CashInOutRepository>();
            services.AddSingleton<ICashVoucherPrintService, PointOfSale.UI.Services.CashVoucherPrintService>();
            services.AddSingleton<IShiftRepository, ShiftRepository>();
            services.AddSingleton<IWastageRepository, WastageRepository>();
            services.AddSingleton<IWastageReasonRepository, WastageReasonRepository>();

            // Restaurant
            services.AddSingleton<ITableRepository, TableRepository>();
            services.AddSingleton<IRoomBookingRepository, RoomBookingRepository>();
            services.AddSingleton<IMenuItemRepository, MenuItemRepository>();
            services.AddSingleton<IMenuCategoryRepository, MenuCategoryRepository>();
            services.AddSingleton<IMenuProfitabilityRepository, MenuProfitabilityRepository>();
            services.AddSingleton<IRestaurantReportRepository, RestaurantReportRepository>();
            services.AddSingleton<IMealPeriodRepository, MealPeriodRepository>();
            services.AddSingleton<IStationRepository, StationRepository>();
            services.AddSingleton<IOrderRepository, OrderRepository>();

            services.AddSingleton<ISupplierPaymentRepository, SupplierPaymentRepository>();
            services.AddSingleton<ISupplierAdvanceRepository, SupplierAdvanceRepository>();
            services.AddSingleton<ICustomerAdvanceRepository, CustomerAdvanceRepository>();
            services.AddSingleton<ICustomerPaymentRepository, CustomerPaymentRepository>();
            services.AddSingleton<ISupplierCreditRepository, SupplierCreditRepository>();
            services.AddSingleton<IExpensesRepository, ExpensesRepository>();
            services.AddSingleton<IExpensesCategoryRepository, ExpensesCategoryRepository>();
            services.AddSingleton<IAccountingRepository, AccountingRepository>();
            services.AddSingleton<IOpeningBalanceRepository, OpeningBalanceRepository>();
            services.AddSingleton<IFundTransferRepository, FundTransferRepository>();
            services.AddSingleton<IInventoryReportRepository, InventoryReportRepository>();
            services.AddSingleton<ILocationRepository, LocationRepository>();
            services.AddSingleton<IBranchRepository, BranchRepository>();
            services.AddSingleton<ICompanyRepository, CompanyRepository>();
            services.AddSingleton<ITaxConfigurationRepository, TaxConfigurationRepository>();
            services.AddSingleton<IBankRepository, BankRepository>();
            services.AddSingleton<IBankBranchRepository, BankBranchRepository>();
            services.AddSingleton<IPaymentTerminalRepository, PaymentTerminalRepository>();
            services.AddSingleton<IAccountMappingRepository, AccountMappingRepository>();

            // Register Services
            services.AddSingleton<IPasswordHasher, PasswordHasher>();
            services.AddSingleton<IAuthService, AuthService>();
            services.AddSingleton<IBatchProductionService, BatchProductionService>();
            services.AddSingleton<ISubRecipeService, SubRecipeService>();
            services.AddSingleton<ISalesReportService, SalesReportService>();
            services.AddSingleton<IConfigurationService, ConfigurationService>();
            services.AddSingleton<IUserSessionService, UserSessionService>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddSingleton<IReportService, CrystalReportService>();
#if NO_CRYSTAL_REPORTS
            services.AddSingleton<ISalesInvoiceReportPreviewService, UnavailableSalesInvoiceReportPreviewService>();
#else
            services.AddSingleton<ISalesInvoiceReportPreviewService, SalesInvoiceReportPreviewService>();
#endif
            services.AddSingleton<IUOMConversionService, PointOfSale.Infrastructure.Service.UOMConversionService>();
            services.AddSingleton<IExcelService, ExcelService>();
            services.AddSingleton<IBarcodeService, BarcodeService>();
            services.AddSingleton<IDiscountProductCatalogService, DiscountProductCatalogService>();
            services.AddSingleton<CloudStorageService>();

            // Other ViewModels are Transient: a new one is created each time you navigate to it.
            services.AddTransient<LoginViewModel>();
            services.AddTransient<LoginView>();
            services.AddTransient<DeviceRegistrationViewModel>();
            services.AddTransient<DeviceRegistrationWindow>();

            services.AddTransient<MainViewModel>();
            services.AddTransient<MainView>();
            services.AddTransient<DashboardViewModel>();

            services.AddTransient<MenuItemViewModel>();
            services.AddTransient<RoomRegisterViewModel>();
            services.AddTransient<RoomBookingViewModel>();
            services.AddTransient<TableViewModel>();
            services.AddTransient<MenuCategoryViewModel>();
            services.AddTransient<MealPeriodViewModel>();
            services.AddTransient<StationViewModel>();
            services.AddTransient<MenuItemListViewModel>();
            services.AddTransient<MenuProfitabilityViewModel>();
            services.AddTransient<RestaurantReportsViewModel>();
            services.AddTransient<SalesViewModel>();
            services.AddTransient<GuideCommissionDialogViewModel>();
            services.AddTransient<GuideQuickAddViewModel>();
            services.AddTransient<GuideCommissionsViewModel>();
            services.AddTransient<GuideCommissionActionDialogViewModel>();
            services.AddTransient<SalesView>();

            services.AddTransient<CashInOutViewModel>();
            services.AddTransient<OpenShiftDialogViewModel>();
            services.AddTransient<CloseShiftDialogViewModel>();
            services.AddTransient<ShiftManagementViewModel>();
            services.AddTransient<SalesListViewModel>();
            services.AddTransient<SalesReportsViewModel>();
            services.AddTransient<DiscountViewModel>();
            services.AddTransient<PromotionViewModel>();
            services.AddTransient<BankPromotionViewModel>();
            services.AddTransient<SalesReturnViewModel>();
            services.AddTransient<ManagerAuthorizationViewModel>();
            services.AddTransient<OpenShiftDialogView>();
            services.AddTransient<CloseShiftDialogView>();
            services.AddTransient<MainSalesReturnViewModel>();

            services.AddTransient<UserViewModel>();
            services.AddTransient<RoleViewModel>();
            services.AddTransient<RoleManagementViewModel>();
            services.AddTransient<UserProfileViewModel>();
            services.AddTransient<SupplierViewModel>();

            services.AddTransient<ProductViewModel>();
            services.AddTransient<ProvisioningViewModel>();
            services.AddTransient<StockTransferViewModel>();
            services.AddTransient<StockAdjustmentViewModel>();
            services.AddTransient<OpeningStockViewModel>();
            services.AddTransient<InternalIssueViewModel>();
            services.AddTransient<BarcodePrintViewModel>();
            services.AddTransient<BatchProductionViewModel>();
            services.AddTransient<SubRecipeViewModel>();
            services.AddTransient<CategoryViewModel>();
            services.AddTransient<UnitMeasureViewModel>();
            services.AddTransient<GoodsReceiveNoteViewModel>();
            services.AddTransient<CancelDocumentDialogViewModel>();
            services.AddTransient<GoodsReceiveNoteApprovalViewModel>();
            services.AddTransient<GoodsPurchaseNoteViewModel>();
            services.AddTransient<GoodsPurchaseNoteApprovalViewModel>();
            services.AddTransient<CustomerViewModel>();
            services.AddTransient<SupplierReturnViewModel>();
            services.AddTransient<SupplierReturnApprovalViewModel>();
            services.AddTransient<BatchSelectionViewModel>();
            services.AddTransient<ProductListViewModel>();
            services.AddTransient<WastageViewModel>();
            services.AddTransient<WastageApprovalViewModel>();
            services.AddTransient<WastageReasonViewModel>();

            services.AddTransient<PriceUpdateViewModel>();

            services.AddTransient<SupplierPaymentTabViewModel>();
            services.AddTransient<SupplierPaymentViewModel>();
            services.AddTransient<SupplierAdvanceViewModel>();
            services.AddTransient<SupplierSettlementViewModel>();
            services.AddTransient<InventoryReportViewModel>();

            services.AddTransient<CustomerPaymentTabViewModel>();
            services.AddTransient<CustomerPaymentViewModel>();
            services.AddTransient<CustomerAdvanceViewModel>();
            services.AddTransient<CustomerSettlementViewModel>();

            services.AddTransient<ExpensesViewModel>();
            services.AddTransient<ExpensesCategoryViewModel>();
            services.AddTransient<FundTransferViewModel>();

            services.AddTransient<AccountInquiryViewModel>();
            services.AddTransient<AccountInquiryView>(provider => new AccountInquiryView
            {
                DataContext = provider.GetRequiredService<AccountInquiryViewModel>()
            });
            services.AddTransient<AccountRegisterViewModel>();
            services.AddTransient<AccountRegisterView>();
            services.AddTransient<AccountTypeRegisterViewModel>();
            services.AddTransient<AccountTypeRegisterWindow>();
            services.AddTransient<OpeningBalanceViewModel>();
            services.AddTransient<OpeningBalanceView>();

            services.AddSingleton<IThemeService, ThemeService>();
            services.AddTransient<AppearanceViewModel>();
            services.AddTransient<SettingsTabViewModel>();
            services.AddTransient<CompanySettingsViewModel>();
            services.AddTransient<TaxConfigurationViewModel>();
            services.AddTransient<BankViewModel>();
            services.AddTransient<PaymentTerminalViewModel>();
            services.AddTransient<AccountMappingViewModel>();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            System.Net.ServicePointManager.SecurityProtocol =
                System.Net.SecurityProtocolType.Tls12 | System.Net.SecurityProtocolType.Tls13;

            // One clear keyboard-focus outline for every button.
            FrameworkElement.FocusVisualStyleProperty.OverrideMetadata(
                typeof(System.Windows.Controls.Button),
                new FrameworkPropertyMetadata(FindResource("AppFocusVisualStyle")));

            // Apply this PC's saved colour theme before any window is created.
            _serviceProvider.GetRequiredService<IThemeService>().LoadSavedTheme();

            // The setup dialog may be the first window shown; don't let its closing end the app.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var activeProfileKey = _serviceProvider.GetRequiredService<IActiveDatabaseContext>().ActiveProfileKey;
            if (!_serviceProvider.GetRequiredService<IDatabaseSetupPrompt>().EnsureConfigured(activeProfileKey))
            {
                Shutdown();
                return;
            }

            var loginView = new LoginView()
            {
                DataContext = _serviceProvider.GetRequiredService<LoginViewModel>()
            };

            ShutdownMode = ShutdownMode.OnLastWindowClose;
            loginView.ShowDialog();
        }

        private static void ConfigureApplicationCulture()
        {
            var culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            culture.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy";
            culture.DateTimeFormat.LongDatePattern = "dd/MM/yyyy";

            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;

            // WPF bindings and DatePicker text use FrameworkElement.Language for culture.
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("en-GB")));
        }
    }
}


