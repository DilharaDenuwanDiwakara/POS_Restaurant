using System;
using System.Windows.Controls;
using System.Windows.Data;

namespace PointOfSale.UI.Views.Sales
{
    /// <summary>
    /// Interaction logic for SalesReportsView.xaml
    /// </summary>
    public partial class SalesReportsView : UserControl
    {
        private static readonly string[] WholeQuantityColumns = { "TotalQuantity", "Qty", "ReturnQuantity" };

        public SalesReportsView()
        {
            InitializeComponent();
        }

        private static bool IsMoneyColumn(string name)
        {
            if (name.IndexOf("Qty", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Quantity", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            return name.IndexOf("Amount", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Vat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Average", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ReportGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            var columnName = e.PropertyName;

            if (PointOfSale.UI.ViewModels.Sales.SalesReportAnalytics.IsHiddenGridColumn(columnName))
            {
                e.Cancel = true;
                return;
            }

            if (!(e.Column is DataGridTextColumn textColumn) || !(textColumn.Binding is Binding binding))
                return;

            if (Array.Exists(WholeQuantityColumns, name => string.Equals(name, columnName, StringComparison.OrdinalIgnoreCase)))
            {
                binding.StringFormat = "N0";
            }
            else if (columnName.EndsWith("Kg", StringComparison.OrdinalIgnoreCase))
            {
                binding.StringFormat = "N3";
            }
            else if (IsMoneyColumn(columnName))
            {
                binding.StringFormat = "N2";
            }
        }
    }
}
