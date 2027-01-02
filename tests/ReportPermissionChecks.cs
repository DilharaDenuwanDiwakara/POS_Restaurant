using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Inventory;
using PointOfSale.Core.Interfaces.Repositories.Restaurant;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Interfaces.Repositories.System;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Inventory;
using PointOfSale.Core.Models.Security;
using PointOfSale.Core.Models.System;
using PointOfSale.Core.Services;
using PointOfSale.UI.Services;
using PointOfSale.UI.ViewModels.Inventory;
using PointOfSale.UI.ViewModels.Restaurant;
using PointOfSale.UI.ViewModels.Sales;
using PointOfSale.UI.ViewModels.Shell;
using PointOfSale.UI.Views.Inventory;
using PointOfSale.UI.Views.Restaurant;
using PointOfSale.UI.Views.Sales;

// Faked data only: nothing here opens a database connection.
class ReportPermissionChecks
{
    class Stub<T> : RealProxy
    {
        readonly Func<IMethodCallMessage, object> call;
        public Stub(Func<IMethodCallMessage, object> call) : base(typeof(T)) { this.call = call; }
        public T Value => (T)GetTransparentProxy();
        public override IMessage Invoke(IMessage message)
        {
            var request = (IMethodCallMessage)message;
            try { return new ReturnMessage(call(request), null, 0, request.LogicalCallContext, request); }
            catch (Exception ex) { return new ReturnMessage(ex, request); }
        }
    }
    static int failures;
    static void Check(bool value, string message) { if (!value) failures++; Console.WriteLine((value ? "PASS: " : "FAIL: ") + message); }
    static void Pump() { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); }

    delegate bool WindowCallback(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    static int refusals;
    static void CloseRefusalBoxes()
    {
        var own = (uint)Process.GetCurrentProcess().Id;
        var seen = new HashSet<IntPtr>();
        new Thread(() =>
        {
            while (true)
            {
                EnumWindows((window, state) =>
                {
                    uint processId; GetWindowThreadProcessId(window, out processId);
                    var title = new System.Text.StringBuilder(64); GetWindowText(window, title, 64);
                    if (processId == own && title.ToString() == "Access Denied")
                    {
                        if (seen.Add(window)) Interlocked.Increment(ref refusals);
                        PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    }
                    return true;
                }, IntPtr.Zero);
                Thread.Sleep(100);
            }
        }) { IsBackground = true }.Start();
    }

    static UserSessionService Session(int role, params string[] keys)
    {
        var session = new UserSessionService();
        session.SetCurrentUser(new User { UserId = 5, Role = role, BranchId = 1 });
        session.SetPermissions(new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase));
        return session;
    }

    static int dataCalls;
    static InventoryReportViewModel Inventory(IUserSessionService session) => new InventoryReportViewModel(
        new Stub<IInventoryReportRepository>(m => { dataCalls++; throw new Exception("faked"); }).Value,
        new Stub<ICategoryRepository>(m => Task.FromResult<IEnumerable<Category>>(new Category[0])).Value,
        new Stub<IBranchRepository>(m => Task.FromResult<IEnumerable<Branch>>(new Branch[0])).Value,
        new Stub<ILocationRepository>(m => null).Value,
        new Stub<IProductRepository>(m => Task.FromResult<IEnumerable<Product>>(new Product[0])).Value,
        new Stub<IThemeService>(m => null).Value,
        session);

    static SalesReportsViewModel Sales(IUserSessionService session)
    {
        var service = new SalesReportService(new Stub<ISalesReportRepository>(m => { dataCalls++; throw new Exception("faked"); }).Value);
        return new SalesReportsViewModel(service,
            new Stub<IBranchRepository>(m => Task.FromResult<IEnumerable<Branch>>(new Branch[0])).Value,
            new Stub<IReportService>(m => { dataCalls++; return null; }).Value,
            new Stub<IExcelService>(m => { dataCalls++; return null; }).Value,
            session,
            new Stub<IThemeService>(m => null).Value);
    }

    static RestaurantReportsViewModel Restaurant(IUserSessionService session) => new RestaurantReportsViewModel(
        new Stub<IRestaurantReportRepository>(m => { dataCalls++; return Task.FromResult(new RestaurantDashboardDto()); }).Value,
        new Stub<IBranchRepository>(m => Task.FromResult<IEnumerable<Branch>>(new Branch[0])).Value,
        session,
        new Stub<IThemeService>(m => null).Value);

    // Calls the method behind a button directly, as if the button had not been disabled
    static void Call(object viewModel, string method)
    {
        var task = (Task)viewModel.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(viewModel, null);
        while (!task.IsCompleted) Pump();
        task.GetAwaiter().GetResult();
    }

    static void Render(Window window, UserControl view, string path)
    {
        window.Content = view; Pump();
        var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var area = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
            context.DrawRectangle(Brushes.White, null, area);
            context.DrawRectangle(new VisualBrush(view), null, area);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    [STAThread] static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        foreach (var resource in new[] { "Converters", "Themes/Colors", "Themes/Theme.TeaGreen", "Themes/Icons", "Components/Text", "Components/Buttons", "Components/Inputs", "Components/Containers", "Components/DataGrids", "Styles/MainViewStyle", "Styles/SalesStyles", "Styles/ViewStyles" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/PointOfSale.UI;component/Resources/" + resource + ".xaml", UriKind.Relative) });
        // The restaurant view uses a Material Design progress bar that App.xaml supplies
        app.Resources["MaterialDesignCircularProgressBar"] = new Style(typeof(ProgressBar));
        CloseRefusalBoxes();

        var invKeys = new[] { ReportPermissions.InventoryCurrentStock, ReportPermissions.InventoryReorderLevel, ReportPermissions.InventoryExpiry, ReportPermissions.InventoryStockLedger };
        var invNames = new[] { "Current Inventory Stock", "Reorder Level List", "Expiry Reach List", "Stock Movement Ledger" };
        var salesKeys = new[] { ReportPermissions.SalesSummary, ReportPermissions.SalesDetail, ReportPermissions.SalesPaymentMode, ReportPermissions.SalesReturnDetail };
        var salesNames = new[] { "Sales Summary", "Sales Detail", "Payment Mode Wise", "Sales Return Detail" };

        for (var i = 0; i < 4; i++)
        {
            var inv = Inventory(Session(2, ReportPermissions.NavInventory, ReportPermissions.InventoryView, invKeys[i]));
            Check(inv.ReportTypes.SequenceEqual(new[] { invNames[i] }) && inv.SelectedReportType == invNames[i] && inv.GenerateReportCommand.CanExecute(null),
                "Only " + invKeys[i] + " lists and selects only " + invNames[i]);
            var sales = Sales(Session(2, ReportPermissions.NavSales, ReportPermissions.SalesView, salesKeys[i]));
            Check(sales.ReportTypes.Select(r => r.DisplayName).SequenceEqual(new[] { salesNames[i] }) && sales.SelectedReportType.DisplayName == salesNames[i] && sales.GenerateReportCommand.CanExecute(null),
                "Only " + salesKeys[i] + " lists and selects only " + salesNames[i]);
        }

        var noInv = Inventory(Session(2, ReportPermissions.NavInventory, ReportPermissions.InventoryView));
        var noSales = Sales(Session(2, ReportPermissions.NavSales, ReportPermissions.SalesView));
        Check(noInv.ReportTypes.Count == 0 && !noInv.GenerateReportCommand.CanExecute(null) && noInv.EmptyStateMessage.Contains("do not have permission"),
            "No inventory report key: empty list, message, Generate disabled");
        Check(noSales.HasNoReports && !noSales.GenerateReportCommand.CanExecute(null) && !noSales.PrintReportCommand.CanExecute(null) && !noSales.ExportCommand.CanExecute(null),
            "No sales report key: Generate, Print and Export disabled");
        Check(Inventory(Session(2, ReportPermissions.NavInventory, invKeys[0])).ReportTypes.Count == 0 &&
              Sales(Session(2, ReportPermissions.NavSales, salesKeys[0])).HasNoReports &&
              Inventory(Session(2, ReportPermissions.InventoryView, invKeys[0])).ReportTypes.Count == 0 &&
              Sales(Session(2, ReportPermissions.SalesView, salesKeys[0])).HasNoReports,
            "A report key alone is not enough without both NAV_ and _VIEW");

        // Permissions removed after the screen opened: the check inside each action must refuse
        var invSession = Session(2, new[] { ReportPermissions.NavInventory, ReportPermissions.InventoryView }.Concat(invKeys).ToArray());
        var salesSession = Session(2, new[] { ReportPermissions.NavSales, ReportPermissions.SalesView }.Concat(salesKeys).ToArray());
        var openInv = Inventory(invSession);
        var openSales = Sales(salesSession);
        openInv.SelectedBranch = null; Pump();
        openSales.SelectedBranch = new Branch { Id = 0 };
        invSession.SetPermissions(new HashSet<string>());
        salesSession.SetPermissions(new HashSet<string>());
        dataCalls = 0; refusals = 0;
        Call(openInv, "GeneratePdfReportAsync"); Thread.Sleep(300);
        foreach (var method in new[] { "GenerateReportAsync", "PrintReportAsync", "ExportAsync" }) { Call(openSales, method); Thread.Sleep(300); }
        Check(refusals == 4 && dataCalls == 0, "Generate, Print and Export refuse on their own and load no data");

        var restaurantNone = Restaurant(Session(2, ReportPermissions.NavRestaurant));
        dataCalls = 0;
        restaurantNone.LoadedCommand.Execute(null); Pump();
        Call(restaurantNone, "GenerateReportAsync");
        Check(!restaurantNone.GenerateReportCommand.CanExecute(null) && dataCalls == 0 && restaurantNone.IsEmpty && restaurantNone.EmptyStateMessage.Contains("do not have permission"),
            "Without REPORT_RESTAURANT_VIEW no dashboard data is loaded");
        var restaurantAll = Restaurant(Session(2, ReportPermissions.NavRestaurant, ReportPermissions.RestaurantView));
        restaurantAll.LoadedCommand.Execute(null); Pump();
        Check(restaurantAll.GenerateReportCommand.CanExecute(null) && dataCalls == 1, "With both restaurant keys the dashboard loads");

        // Menu visibility, without building the whole shell
        Func<IUserSessionService, MainViewModel> shell = session =>
        {
            var model = (MainViewModel)FormatterServices.GetUninitializedObject(typeof(MainViewModel));
            typeof(MainViewModel).GetField("_userSessionService", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(model, session);
            return model;
        };
        Check(!shell(Session(2, ReportPermissions.NavSales)).CanNavRestaurantReport && shell(Session(2, ReportPermissions.NavRestaurant)).CanNavRestaurantReport,
            "Restaurant Reports menu follows NAV_REPORT_RESTAURANT only");

        var admin = Session(1);
        var adminInv = Inventory(admin);
        var adminSales = Sales(admin);
        var adminShell = shell(admin);
        Check(adminInv.ReportTypes.Count == 4 && adminSales.ReportTypes.Count == 4 && adminInv.CanViewData && Restaurant(admin).CanViewData &&
              adminShell.CanNavInvReport && adminShell.CanNavSalesReport && adminShell.CanNavRestaurantReport, "Admin sees everything");

        // Sales menus and Restaurant Reports: menu entry, its binding and the screen-opening guard
        var menus = new[]
        {
            new[] { "NavigateToInvoicesCommand", "CanNavInvoices", "NAV_INVOICE", "SalesListViewModel" },
            new[] { "NavigateToShiftManagementCommand", "CanNavShiftManagement", "NAV_SHIFT_MANAGEMENT", "ShiftManagementViewModel" },
            new[] { "NavigateToGuideCommissionCommand", "CanNavGuideCommission", "NAV_GUIDE_COMMISSION", "GuideCommissionsViewModel" },
            new[] { "NavigateToDiscountCommand", "CanNavDiscount", "NAV_DISCOUNT", "DiscountViewModel" },
            new[] { "NavigateToPromotionCommand", "CanNavPromotion", "NAV_PROMOTION", "PromotionViewModel" },
            new[] { "NavigateToBankPromotionCommand", "CanNavBankPromotion", "NAV_BANK_PROMOTION", "BankPromotionViewModel" },
            new[] { "NavigateToMainSalesReturnCommand", "CanNavMainSalesReturn", "NAV_SALES_RETURN", "MainSalesReturnViewModel" },
            new[] { "NavigateToCustomerCommand", "CanNavCustomer", "NAV_CUSTOMER", "CustomerViewModel" },
            new[] { "NavigateToRestaurantReportCommand", "CanNavRestaurantReport", "NAV_REPORT_RESTAURANT", "RestaurantReportsViewModel" }
        };
        var markup = File.ReadAllText(Path.Combine(args[1], @"PointOfSale.UI\Views\Shell\MainView.xaml"));
        Func<IUserSessionService, string, bool> visible = (session, property) => (bool)typeof(MainViewModel).GetProperty(property).GetValue(shell(session));
        Func<IUserSessionService, string, bool> opens = (session, screen) =>
        {
            var type = typeof(MainViewModel).Assembly.GetTypes().Single(t => t.Name == screen);
            var requested = false;
            var model = shell(session);
            var provider = new Stub<IServiceProvider>(m => { requested = true; return FormatterServices.GetUninitializedObject(type); }).Value;
            typeof(MainViewModel).GetField("_serviceProvider", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(model, provider);
            typeof(MainViewModel).GetMethod("NavigateTo", BindingFlags.NonPublic | BindingFlags.Instance).MakeGenericMethod(type).Invoke(model, new object[] { "Test" });
            return requested;
        };
        foreach (var menu in menus)
        {
            var item = markup.Substring(markup.IndexOf("{Binding " + menu[0] + "}", StringComparison.Ordinal));
            item = item.Substring(0, item.IndexOf("</RadioButton>", StringComparison.Ordinal));
            var own = Session(2, menu[2]);
            var others = Session(2, menus.Where(m => m[2] != menu[2]).Select(m => m[2]).ToArray());
            Check(item.Contains("{Binding " + menu[1] + ",") && visible(own, menu[1]) && opens(own, menu[3]) && !visible(others, menu[1]) && !opens(others, menu[3]),
                menu[3] + " is shown and opens only with " + menu[2]);
        }

        var dilhara = Session(2, "ACCESS_POS_TERMINAL", "NAV_INVOICE", "SALES_INVOICE_VIEW", ReportPermissions.NavSales, ReportPermissions.SalesSummary, ReportPermissions.SalesView);
        Check(menus.Where(m => visible(dilhara, m[1])).Select(m => m[2]).SequenceEqual(new[] { "NAV_INVOICE" }) &&
              visible(dilhara, "CanNavSalesReport") && !visible(dilhara, "CanNavInvReport") &&
              Sales(dilhara).ReportTypes.Select(r => r.DisplayName).SequenceEqual(new[] { "Sales Summary" }),
            "Dilhara sees only Invoices and Sales Reports > Sales Summary");
        Check(menus.All(m => visible(Session(1), m[1]) && opens(Session(1), m[3])), "Admin sees and opens every one of these screens");

        var window = new Window { Width = 1280, Height = 760, ShowInTaskbar = false };
        window.Show();
        Render(window, new InventoryReportView { DataContext = noInv }, Path.Combine(args[0], "inventory-none.png"));
        Render(window, new SalesReportsView { DataContext = noSales }, Path.Combine(args[0], "sales-none.png"));
        Render(window, new RestaurantReportsView { DataContext = restaurantNone }, Path.Combine(args[0], "restaurant-none.png"));
        Console.WriteLine("Output: " + args[0]);
        app.Shutdown();
        return failures;
    }
}
