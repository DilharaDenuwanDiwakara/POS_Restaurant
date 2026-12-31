using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClosedXML.Excel;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;
using PointOfSale.Core.Models.Security;
using PointOfSale.Core.Services;
using PointOfSale.Infrastructure.Repositories.Sales;
using PointOfSale.Infrastructure.Service;
using PointOfSale.UI.ViewModels.Sales;
using PointOfSale.UI.Views.Sales;

// Faked data only: nothing here opens a database connection.
class CustomerLoyaltyChecks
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
    static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    static void Pump() { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); }

    delegate bool WindowCallback(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    // Closes the "saved successfully" message boxes of this process so the checks can continue
    static void CloseMessageBoxes()
    {
        var own = (uint)Process.GetCurrentProcess().Id;
        new Thread(() =>
        {
            while (true)
            {
                EnumWindows((window, state) =>
                {
                    uint processId; GetWindowThreadProcessId(window, out processId);
                    var title = new System.Text.StringBuilder(64); GetWindowText(window, title, 64);
                    if (processId == own && title.ToString() == "Success") PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    return true;
                }, IntPtr.Zero);
                Thread.Sleep(100);
            }
        }) { IsBackground = true }.Start();
    }

    static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var item in Find<T>(child)) yield return item;
        }
    }

    static void Snapshot(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var area = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            context.DrawRectangle(Brushes.White, null, area);
            context.DrawRectangle(new VisualBrush(element), null, area);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    static List<Customer> Customers() => new List<Customer>
    {
        new Customer { Id = 7, CustomerName = "Nimal Perera", ContactNumber = "0771234567", BillingAddress = "Kandy", CreditLimit = 5000, CreatedBy = 3, IsActive = true },
        new Customer { Id = 8, CustomerName = "Kamala Silva", ContactNumber = "0712345678", IsActive = true }
    };

    static DataTable LoyaltyList()
    {
        var table = new DataTable("uspGetCustomerLoyaltyList");
        table.Columns.Add("RowNo", typeof(long));
        table.Columns.Add("CustomerId", typeof(int));
        table.Columns.Add("CustomerName", typeof(string));
        table.Columns.Add("ContactNumber", typeof(string));
        table.Columns.Add("BillingAddress", typeof(string));
        table.Columns.Add("LoyaltyPoints", typeof(int));
        table.Columns.Add("Remark", typeof(string));
        for (var i = 1; i <= 45; i++)
            table.Rows.Add((long)i, i, "Customer " + i, "07" + i.ToString("00000000"),
                i == 2 ? (object)"No. 125/3, Temple Road, Peradeniya, Kandy" : DBNull.Value,
                i * 10, i == 1 ? "DO NOT QUOTE POINTS. Duplicate number" : string.Empty);
        return table;
    }

    [STAThread] static void Main(string[] args)
    {
        var output = args[0];
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        foreach (var resource in new[] { "Converters", "Themes/Colors", "Themes/Theme.TeaGreen", "Themes/Icons", "Components/Text", "Components/Buttons", "Components/Inputs", "Components/Containers", "Components/DataGrids", "Styles/MainViewStyle", "Styles/SalesStyles", "Styles/ViewStyles" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/PointOfSale.UI;component/Resources/" + resource + ".xaml", UriKind.Relative) });
        CloseMessageBoxes();

        var created = new List<Customer>();
        var updated = new List<Customer>();
        var repository = new Stub<ICustomerRepository>(m =>
        {
            if (m.MethodName == "GetAllAsync") return Task.FromResult<IEnumerable<Customer>>(Customers());
            if (m.MethodName == "CreateAsync") { created.Add((Customer)m.Args[0]); return Task.FromResult(99); }
            if (m.MethodName == "UpdateAsync") { updated.Add((Customer)m.Args[0]); return Task.CompletedTask; }
            throw new Exception("Unexpected repository call: " + m.MethodName);
        }).Value;
        var user = new User { UserId = 42, FullName = "Test \"Tester\" User" };
        var session = new Stub<IUserSessionService>(m => m.MethodName == "get_CurrentUser" ? (object)user : user.UserId).Value;
        var excel = new ExcelService(null, null);

        var vm = new CustomerViewModel(repository, session, excel);
        var view = new CustomerView { DataContext = vm };
        var window = new Window { Content = view, Width = 1150, Height = 700, ShowInTaskbar = false };
        window.Show(); Pump();
        var grid = Find<DataGrid>(view).Single();
        Check(grid.SelectedItem == null && !vm.IsEditing && vm.SaveButtonText == "Save", "The screen opens with a blank form");

        grid.SelectedItem = vm.CustomerList[0]; Pump();
        Check(vm.SaveButtonText == "Update" && vm.CustomerId == 7 && vm.CustomerName == "Nimal Perera", "Selecting a row loads it in Update mode");
        Snapshot((FrameworkElement)window.Content, Path.Combine(output, "customer-screen.png"));
        vm.LoadCustomerCommand.Execute(null); Pump();
        Check(vm.IsEditing && vm.CustomerId == 7, "Refresh keeps Update mode");
        vm.SearchQuery = "Kamala"; Pump();
        Check(vm.IsEditing && vm.CustomerId == 7, "A search that hides the row keeps Update mode");
        vm.SearchQuery = string.Empty; Pump();

        vm.SaveCustomerCommand.Execute(null); Pump();
        Check(created.Count == 0 && updated.Count == 1, "Saving an existing customer updates and does not add a row");
        Check(updated[0].Id == 7 && updated[0].UpdatedBy == 42 && updated[0].CreatedBy == 3, "The update carries the logged-in user");
        Check(updated[0].CreditLimit == 5000, "The update keeps the credit limit");
        Check(!vm.IsEditing && string.IsNullOrEmpty(vm.CustomerName), "The form is blank after saving");

        grid.SelectedItem = vm.CustomerList[1]; Pump();
        vm.NewCustomerCommand.Execute(null); Pump();
        Check(!vm.IsEditing && vm.CustomerId == 0 && grid.SelectedItem == null, "New returns to a blank form");
        vm.CustomerName = "Sunil Fernando"; vm.ContactNumber = "0761112223";
        vm.SaveCustomerCommand.Execute(null); Pump();
        Check(created.Count == 1 && updated.Count == 1 && created[0].CreatedBy == 42, "Saving a new customer adds one row");

        var buttons = Find<Button>(view).Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
        Check(buttons.Contains("Export Excel") && buttons.Contains("Export PDF") && buttons.Contains("New"), "The Customer screen shows both export buttons");
        var popup = new CustomerWindow { DataContext = new CustomerViewModel(repository, session), ShowInTaskbar = false };
        popup.Show(); Pump();
        Check(!Find<Button>(popup).Any(b => b.IsVisible && (b.Content as string ?? string.Empty).StartsWith("Export")), "The POS popup has no export buttons");

        // The private row mapper, fed with the column uspGetAllCustomer returns
        var row = new DataTable();
        row.Columns.Add("Id", typeof(int)); row.Columns.Add("Name", typeof(string)); row.Columns.Add("ContactNumber", typeof(string));
        row.Columns.Add("Balance", typeof(decimal)); row.Columns.Add("IsActive", typeof(bool)); row.Columns.Add("CreditLimit", typeof(decimal));
        row.Rows.Add(1, "A", "0770000000", 0m, true, 2500m);
        var reader = row.CreateDataReader(); reader.Read();
        var map = typeof(CustomerRepository).GetMethod("MapCustomer", BindingFlags.NonPublic | BindingFlags.Instance);
        var mapper = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CustomerRepository));
        Check(((Customer)map.Invoke(mapper, new object[] { reader })).CreditLimit == 2500, "The credit limit is read from the database row");

        var data = LoyaltyList();
        var info = "Printed: 31/12/2026 10:00  |  Printed by: " + user.FullName;
        var xlsx = Path.Combine(output, "CustomerLoyaltyList.xlsx");
        excel.ExportCustomerLoyaltyList(data, info, xlsx);
        using (var workbook = new XLWorkbook(xlsx))
        {
            var sheet = workbook.Worksheets.First();
            Check(sheet.Cell(1, 1).GetString() == "Customer Loyalty List" && sheet.Cell(2, 1).GetString() == info, "Excel has the title and printed line");
            var headers = Enumerable.Range(1, 10).Select(i => sheet.Cell(4, i).GetString());
            Check(string.Join("|", headers) == "No|Customer Name|Contact Number|Address|Loyalty Points|Called|Correct Name|Correct Number|Correct Address|Remark", "Excel columns are in the requested order");
            Check(sheet.LastRowUsed().RowNumber() - 4 == data.Rows.Count, "Excel row count matches the data");
            Check(Enumerable.Range(0, 45).All(i => sheet.Cell(5 + i, 3).DataType == XLDataType.Text && sheet.Cell(5 + i, 3).GetString() == (string)data.Rows[i]["ContactNumber"]), "Phone numbers are text with the leading 0");
            var setup = sheet.PageSetup;
            Check(setup.PaperSize == XLPaperSize.A4Paper && setup.PageOrientation == XLPageOrientation.Landscape && setup.PagesWide == 1 && setup.PagesTall == 0, "Excel prints A4 landscape, one page wide");
            Check(setup.FirstRowToRepeatAtTop == 4 && setup.LastRowToRepeatAtTop == 4 && sheet.Row(5).Height >= 30, "Excel repeats the header and has writing height");
        }

        var pdf = Path.Combine(output, "CustomerLoyaltyList.pdf");
        CustomerViewModel.ExportLoyaltyListPdf(data, info, pdf);
        Check(new FileInfo(pdf).Length > 0, "PDF is written by the report");
        Console.WriteLine("Output: " + output);
        app.Shutdown();
    }
}
