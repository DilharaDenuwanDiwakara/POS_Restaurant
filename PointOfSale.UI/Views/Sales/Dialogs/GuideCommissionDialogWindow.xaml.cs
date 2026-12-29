using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PointOfSale.UI.Views.Sales.Dialogs
{
    public partial class GuideCommissionDialogWindow : Window
    {
        public GuideCommissionDialogWindow()
        {
            InitializeComponent();
            Behaviors.DialogKeyboard.Attach(this, handleEnter: false);
            PreviewKeyDown += OnDialogPreviewKeyDown;
            Loaded += (sender, args) => Dispatcher.BeginInvoke(new Action(() =>
            {
                CommissionPercentTextBox.Focus();
                CommissionPercentTextBox.SelectAll();
            }), DispatcherPriority.Input);
        }

        private bool _enterInProgress;

        private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Return)
                return;

            if (e.IsRepeat) { e.Handled = true; return; }

            var focused = Keyboard.FocusedElement;
            if (focused is ComboBox combo && combo.IsDropDownOpen) return; // picks the highlighted guide
            if (focused is Button button && !button.IsDefault) return;      // Cancel / presets act as buttons

            var viewModel = DataContext as ViewModels.Sales.GuideCommissionDialogViewModel;
            if (viewModel == null || _enterInProgress) return;

            e.Handled = true;
            _enterInProgress = true;
            try
            {
                var valid = decimal.TryParse(CommissionPercentTextBox.Text, NumberStyles.Number,
                                CultureInfo.CurrentCulture, out var percent) && percent >= 0m && percent <= 100m;
                if (valid)
                    CommissionPercentTextBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

                switch (viewModel.SubmitFromKeyboard(valid))
                {
                    case ViewModels.Sales.GuideCommissionDialogViewModel.KeyboardSubmitResult.InvalidCommission:
                        CommissionPercentTextBox.Focus();
                        CommissionPercentTextBox.SelectAll();
                        break;
                    case ViewModels.Sales.GuideCommissionDialogViewModel.KeyboardSubmitResult.NeedGuideOrNote:
                        GuideNoteTextBox.Focus();
                        GuideNoteTextBox.SelectAll();
                        break;
                }
            }
            finally
            {
                _enterInProgress = false;
            }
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
