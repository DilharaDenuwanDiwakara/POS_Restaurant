using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PointOfSale.UI.ViewModels.Sales;

namespace PointOfSale.UI.Views.Sales.Dialogs
{
    public partial class GuideCommissionActionWindow : Window
    {
        public GuideCommissionActionWindow()
        {
            InitializeComponent();
            DataContextChanged += (sender, args) =>
            {
                if (args.OldValue is GuideCommissionActionDialogViewModel oldVm)
                    oldVm.RequestClose -= OnRequestClose;
                if (args.NewValue is GuideCommissionActionDialogViewModel newVm)
                    newVm.RequestClose += OnRequestClose;
            };
            Loaded += (sender, args) =>
            {
                if (AmountTextBox.IsVisible)
                {
                    AmountTextBox.Focus();
                    AmountTextBox.SelectAll();
                }
            };
        }

        private void OnRequestClose(bool result)
        {
            DialogResult = result;
        }

        private void DecimalAmount_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !IsValidDecimalInput(sender as TextBox, e.Text);
        }

        private void DecimalAmount_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text) ||
                !IsValidDecimalInput(sender as TextBox, e.DataObject.GetData(DataFormats.Text) as string))
                e.CancelCommand();
        }

        private static bool IsValidDecimalInput(TextBox textBox, string input)
        {
            if (textBox == null || string.IsNullOrEmpty(input))
                return false;

            var candidate = textBox.Text.Remove(textBox.SelectionStart, textBox.SelectionLength)
                .Insert(textBox.SelectionStart, input);
            return decimal.TryParse(candidate, NumberStyles.Number, CultureInfo.CurrentCulture, out _);
        }
    }
}
