using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PointOfSale.UI.ViewModels.Sales;

namespace PointOfSale.UI.Views.Sales
{
    /// <summary>
    /// Interaction logic for SalesView.xaml
    /// </summary>
    public partial class SalesView : Window, Behaviors.ISearchFocusReturn
    {
        private SalesViewModel ViewModel => DataContext as SalesViewModel;
        private TextBox _lastFocusedTextBox;

        public SalesView()
        {
            InitializeComponent();

            this.Loaded += SalesView_Loaded;
            this.Unloaded += SalesView_Unloaded;
            this.DataContextChanged += SalesView_DataContextChanged;
            this.PreviewGotKeyboardFocus += SalesView_PreviewGotKeyboardFocus;
        }

        #region Initialization & Cleanup
        private async void SalesView_Loaded(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
            {
                await ViewModel.InitializeAsync();
            }

            // Always start with focus on the barcode scanner input
            SetInitialFocus();
        }
        private void SalesView_Unloaded(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
            {
                ViewModel.StopProductStockRefreshTimer();
                ViewModel.RequestCashFocus -= OnRequestCashFocus;
                ViewModel.RequestBillDiscountFocus -= OnRequestBillDiscountFocus;
                ViewModel.RequestBarcodeFocus -= OnRequestBarcodeFocus;
            }
        }
        private void SalesView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // Unsubscribe from old ViewModel events
            if (e.OldValue is SalesViewModel oldViewModel)
            {
                oldViewModel.RequestCashFocus -= OnRequestCashFocus;
                oldViewModel.RequestBillDiscountFocus -= OnRequestBillDiscountFocus;
                oldViewModel.RequestBarcodeFocus -= OnRequestBarcodeFocus;
            }

            // Subscribe to new ViewModel events
            if (e.NewValue is SalesViewModel newViewModel)
            {
                newViewModel.RequestCashFocus += OnRequestCashFocus;
                newViewModel.RequestBillDiscountFocus += OnRequestBillDiscountFocus;
                newViewModel.RequestBarcodeFocus += OnRequestBarcodeFocus;
            }
        }
        private void SalesView_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.NewFocus is TextBox tb)
            {
                _lastFocusedTextBox = tb;
            }
        }
        #endregion

        #region Dialog Openers
        private void PromoCodeButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Dialogs.PromoCodeWindow
            {
                DataContext = this.DataContext,
                Owner = this
            };
            dialog.ShowDialog();
        }
        #endregion

        #region Focus Management
        private void SetInitialFocus()
        {
            FocusControl(BarcodeTextBox);
        }
        // Event Handlers called by ViewModel
        private void OnRequestBarcodeFocus() => FocusControl(BarcodeTextBox);
        private void OnRequestCashFocus() => FocusControl(TxtAmountGiven);
        private void OnRequestBillDiscountFocus() => FocusControl(TxtLineDiscountPercent);
        private void FocusControl(Control control)
        {
            if (control == null) return;

            // Use Dispatcher to ensure UI is ready before focusing
            Dispatcher.BeginInvoke(new Action(() =>
            {
                control.Focus();
                if (control is TextBox tb) tb.SelectAll();
            }), DispatcherPriority.Input);
        }
        #endregion

        #region Input Event Handlers
        private void BarcodeTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Return) return;
            e.Handled = true;

            // Repeats and an empty box do nothing: Enter here only ever adds an item.
            if (e.IsRepeat) return;
            var box = sender as TextBox ?? BarcodeTextBox;
            if (string.IsNullOrWhiteSpace(box.Text)) return;

            HandleBarcodeEnter(box);
        }
        private void ProductComboBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            HandleProductComboEnter(sender as ComboBox ?? ProductComboBox);
        }

        private void DigitsOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (!IsDigitsOnly(e.Text))
            {
                e.Handled = true;
                return;
            }

            if (sender == CardReferenceNumberTextBox && WouldExceedMaxLength(CardReferenceNumberTextBox, e.Text, 8))
            {
                e.Handled = true;
            }
        }

        private void DigitsOnly_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }

            var text = e.DataObject.GetData(DataFormats.Text) as string;
            if (!IsDigitsOnly(text))
            {
                e.CancelCommand();
                return;
            }

            if (sender == CardReferenceNumberTextBox && WouldExceedMaxLength(CardReferenceNumberTextBox, text, 8))
            {
                e.CancelCommand();
            }
        }

        private void DecimalAmount_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !IsDecimalAmountInput(e.Text);
        }

        private void DecimalAmount_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }

            var text = e.DataObject.GetData(DataFormats.Text) as string;
            if (!IsDecimalAmountInput(text))
                e.CancelCommand();
        }

        private void AlphanumericOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !IsAlphanumericOnly(e.Text);
        }

        private void AlphanumericOnly_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }

            var text = e.DataObject.GetData(DataFormats.Text) as string;
            if (!IsAlphanumericOnly(text))
                e.CancelCommand();
        }

        private void HandleBarcodeEnter(TextBox sourceTextBox)
        {
            var submittedCode = sourceTextBox?.Text;
            var wasAdded = ViewModel?.SubmitBarcodeEntry(submittedCode) == true;

            if (sourceTextBox != null)
            {
                sourceTextBox.Clear();
                sourceTextBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            }

            if (wasAdded)
            {
                FocusControl(BarcodeTextBox);
                return;
            }

            // No exact code match: keep focus ready for the next scan/manual retry.
            FocusControl(BarcodeTextBox);
        }

        private void HandleProductComboEnter(ComboBox sourceComboBox)
        {
            // 1. Force the ComboBox to commit the selection
            var binding = sourceComboBox?.GetBindingExpression(ComboBox.SelectedItemProperty);
            binding?.UpdateSource();

            // 2. Execute Add Command
            if (ViewModel?.AddProductCommand.CanExecute(null) == true)
            {
                ViewModel.AddProductCommand.Execute(null);

                // 3. UX: Clear search text and return focus to barcode for next item
                if (ProductComboBox != null) ProductComboBox.Text = string.Empty;
                FocusControl(BarcodeTextBox);
            }
        }
        #endregion

        #region Keyboard Shortcuts
        // KEY MAP: F1-F4 payment method, F5 bill discount, F6 guide commission, F7 pre-bill,
        // F8 recall bills, F9 settle, Up/Down select line, +/- quantity, Delete remove line.
        // Every shortcut runs the same command (and CanExecute rule) as its button.
        private DispatcherTimer _messageTimer;

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled || ViewModel == null) return;

            if (HandleShortcut(e))
                e.Handled = true;
        }

        private bool HandleShortcut(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;

            // A held-down Enter must never fire twice (double add / double settle).
            if ((key == Key.Enter || key == Key.Return) && e.IsRepeat)
                return true;

            if (key == Key.G && modifiers == ModifierKeys.Alt)
                return RunOnce(e, () => RunOrExplain(ViewModel.OpenGuideCommissionCommand, null, "Guide commission is not available right now."));

            if (modifiers != ModifierKeys.None && modifiers != ModifierKeys.Shift)
                return false;

            switch (key)
            {
                case Key.F1: return RunOnce(e, () => SelectPaymentMethodByKey(PointOfSale.Core.Enums.SalesPaymentMethod.CASH));
                case Key.F2: return RunOnce(e, () => SelectPaymentMethodByKey(PointOfSale.Core.Enums.SalesPaymentMethod.CARD));
                case Key.F3: return RunOnce(e, () => SelectPaymentMethodByKey(PointOfSale.Core.Enums.SalesPaymentMethod.CREDIT));
                case Key.F4: return RunOnce(e, () => SelectPaymentMethodByKey(PointOfSale.Core.Enums.SalesPaymentMethod.BANK_TRANSFER));

                case Key.F5:
                    return RunOnce(e, () =>
                    {
                        if (!ViewModel.IsDiscountEnabled)
                            ShowMessage("Bill discount is locked while a guide commission is active.");
                        else
                            RunOrExplain(ViewModel.EnableDiscountCommad, null, "Bill discount is not available right now.");
                    });

                case Key.F6:
                    return RunOnce(e, () => RunOrExplain(ViewModel.OpenGuideCommissionCommand, null,
                        ViewModel.IsProcessing ? "A sale is being processed. Please wait." : "Guide commission is not available right now."));

                case Key.F7:
                    return RunOnce(e, () => RunOrExplain(ViewModel.PrintPreBillCommand, null, ViewModel.GetPrintPreBillBlockedReason()));

                case Key.F8:
                    return RunOnce(e, () => RunOrExplain(ViewModel.RecallHeldSaleCommand, null,
                        ViewModel.IsProcessing ? "A sale is being processed. Please wait." : "Recall is not available right now."));

                case Key.F9:
                    return RunOnce(e, () => RunOrExplain(ViewModel.SaveAndPrintCommand, null, ViewModel.GetSettleBlockedReason()));

                case Key.Up:
                case Key.Down:
                    if (!CanUseBillNavigationKeys()) return false;
                    ViewModel.SelectAdjacentCartItem(key == Key.Up ? -1 : 1);
                    ScrollSelectedLineIntoView();
                    return true;

                case Key.Add:
                case Key.OemPlus:
                    if (!CanUseBillEditKeys()) return false;
                    return RunOnce(e, () => ChangeSelectedQuantity(ViewModel.IncreaseQuantityCommand));

                case Key.Subtract:
                case Key.OemMinus:
                    if (!CanUseBillEditKeys()) return false;
                    return RunOnce(e, () => ChangeSelectedQuantity(ViewModel.DecreaseQuantityCommand));

                case Key.Delete:
                    if (!CanUseBillEditKeys()) return false;
                    return RunOnce(e, () =>
                    {
                        if (ViewModel.SelectedCartItem == null)
                            ShowMessage("Select a bill line first (Up / Down).");
                        else
                            RunOrExplain(ViewModel.RemoveItemCommand, null, "This line cannot be removed right now.");
                    });

                case Key.Escape:
                    if (Keyboard.FocusedElement is ComboBox escCombo && escCombo.IsDropDownOpen) return false;
                    if (Keyboard.FocusedElement is ComboBoxItem) return false;
                    HandleEscape();
                    return true;
            }

            return false;
        }

        /// <summary>Runs an action once per physical key press; repeats are swallowed.</summary>
        private static bool RunOnce(KeyEventArgs e, Action action)
        {
            if (!e.IsRepeat)
                action();
            return true;
        }

        private void RunOrExplain(ICommand command, object parameter, string blockedReason)
        {
            if (command != null && command.CanExecute(parameter))
            {
                ShowMessage(null);
                command.Execute(parameter);
                return;
            }

            ShowMessage(string.IsNullOrWhiteSpace(blockedReason) ? "That action is not available right now." : blockedReason);
        }

        private void SelectPaymentMethodByKey(PointOfSale.Core.Enums.SalesPaymentMethod method)
        {
            // Same command as the button, except that pressing the key of the method that is already
            // open just returns to its field instead of closing it.
            if (ViewModel.IsPaymentMethodActive(method))
            {
                FocusPaymentField();
                return;
            }

            if (ViewModel.SelectPaymentMethodCommand?.CanExecute(method) == true)
            {
                ShowMessage(null);
                ViewModel.SelectPaymentMethodCommand.Execute(method);
                FocusPaymentField();
            }
            else
            {
                ShowMessage("That payment method is not available right now.");
            }
        }

        private void FocusPaymentField()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var target = FindFirstVisibleTextBox(PaymentPanel);
                if (target != null)
                {
                    target.Focus();
                    target.SelectAll();
                }
            }), DispatcherPriority.Loaded);
        }

        private static TextBox FindFirstVisibleTextBox(DependencyObject root)
        {
            if (root == null) return null;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (child is UIElement ui && !ui.IsVisible) continue;
                if (child is TextBox tb && tb.IsEnabled && tb.Focusable) return tb;
                var found = FindFirstVisibleTextBox(child);
                if (found != null) return found;
            }
            return null;
        }

        private void ChangeSelectedQuantity(ICommand command)
        {
            var line = ViewModel.SelectedCartItem;
            if (line == null)
            {
                ShowMessage("Select a bill line first (Up / Down).");
                return;
            }

            RunOrExplain(command, line, "This quantity cannot be changed.");
        }

        private bool IsTextEntryFocused(out TextBox textBox)
        {
            textBox = Keyboard.FocusedElement as TextBox;
            return textBox != null || Keyboard.FocusedElement is PasswordBox || Keyboard.FocusedElement is ComboBox;
        }

        // + - Delete edit the text while typing; in the search box they act on the bill only when it is empty.
        private bool CanUseBillEditKeys()
        {
            if (IsTextEntryFocused(out var textBox))
                return ReferenceEquals(textBox, BarcodeTextBox) && string.IsNullOrEmpty(BarcodeTextBox.Text);

            return !(Keyboard.FocusedElement is DataGridCell cell && cell.IsEditing);
        }

        // Up/Down pick a bill line from the search box or from neutral focus; other inputs keep their own arrows.
        private bool CanUseBillNavigationKeys()
        {
            var focused = Keyboard.FocusedElement;
            if (ReferenceEquals(focused, BarcodeTextBox)) return true;
            if (focused is TextBox || focused is PasswordBox || focused is ComboBox || focused is ComboBoxItem ||
                focused is ListBoxItem || focused is DataGridCell || focused is DataGrid)
                return false;
            return true;
        }

        private void ScrollSelectedLineIntoView()
        {
            if (CartGrid != null && ViewModel.SelectedCartItem != null)
                CartGrid.ScrollIntoView(ViewModel.SelectedCartItem);
        }

        private void ShowMessage(string message)
        {
            if (ViewModel == null) return;
            ViewModel.ShortcutMessage = message;

            if (_messageTimer == null)
            {
                _messageTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _messageTimer.Tick += (s, e) =>
                {
                    _messageTimer.Stop();
                    if (ViewModel != null) ViewModel.ShortcutMessage = null;
                };
            }

            _messageTimer.Stop();
            if (!string.IsNullOrEmpty(message))
                _messageTimer.Start();
        }

        private void TxtAmountGiven_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Return) return;

            e.Handled = true;
            if (e.IsRepeat || ViewModel == null) return;

            TxtAmountGiven.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

            if (!ViewModel.IsCashAmountEnough)
            {
                ShowMessage("Amount given is less than the balance (" + ViewModel.RemainingBalance.ToString("N2") + "). Enter at least the balance.");
                TxtAmountGiven.SelectAll();
                return;
            }

            if (ViewModel.AddPaymentCommand?.CanExecute(null) == true)
            {
                ShowMessage(null);
                ViewModel.AddPaymentCommand.Execute(null);
                // Payment is added; F9 settles. Keep focus somewhere safe meanwhile.
                FocusControl(BarcodeTextBox);
            }
            else
            {
                ShowMessage("The payment cannot be added yet.");
            }
        }

        public void FocusSearch() => FocusControl(BarcodeTextBox);

        private void HandleEscape()
        {
            if (ViewModel == null) return;

            if (ViewModel.SelectedPaymentMethod != null)
            {
                // If Payment panel is open, close it
                ViewModel.SelectedPaymentMethod = null;
            }

            FocusControl(BarcodeTextBox);
        }
        #endregion

        #region Touch Keypad Support
        private void NumberButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn)) return;
            string value = btn.Content?.ToString();
            if (string.IsNullOrEmpty(value)) return;

            HandleKeypadInput(value);
        }
        private void ClearKeyButton_Click(object sender, RoutedEventArgs e)
        {
            // 1. Clear active textbox target (focused or last-focused)
            var targetTextBox = GetTargetTextBoxForKeypad();
            if (targetTextBox != null)
            {
                targetTextBox.Clear();
                targetTextBox.Focus();
                targetTextBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                return;
            }

            // 2. If nothing is focused, but we are in Cash Mode, clear that amount
            if (ViewModel?.IsPaymentTypeCash == true)
            {
                ViewModel.CustomerGaveAmount = 0;
            }
        }
        private void BackspaceButton_Click(object sender, RoutedEventArgs e)
        {
            var targetTextBox = GetTargetTextBoxForKeypad();
            if (targetTextBox != null)
            {
                ApplyBackspaceToTextBox(targetTextBox);
                return;
            }

            if (ViewModel?.IsPaymentTypeCash == true)
            {
                var currentStr = ViewModel.CustomerGaveAmount.ToString("0.##");
                if (string.IsNullOrEmpty(currentStr) || currentStr == "0")
                {
                    ViewModel.CustomerGaveAmount = 0;
                    return;
                }

                var newStr = currentStr.Substring(0, currentStr.Length - 1);
                if (string.IsNullOrWhiteSpace(newStr) || newStr == ".")
                {
                    ViewModel.CustomerGaveAmount = 0;
                    return;
                }

                if (decimal.TryParse(newStr, out decimal newAmount))
                {
                    ViewModel.CustomerGaveAmount = newAmount;
                }
                else
                {
                    ViewModel.CustomerGaveAmount = 0;
                }
            }
        }
        private void EnterKeyButton_Click(object sender, RoutedEventArgs e)
        {
            // If product combo is active, keypad Enter should add selected product.
            if (ProductComboBox?.IsKeyboardFocusWithin == true || Keyboard.FocusedElement is ComboBox)
            {
                HandleProductComboEnter(ProductComboBox);
                return;
            }

            // If barcode textbox is active/last-active, keypad Enter should run barcode flow.
            var targetTextBox = GetTargetTextBoxForKeypad();
            if (targetTextBox == BarcodeTextBox)
            {
                HandleBarcodeEnter(BarcodeTextBox);
                return;
            }

            // If a product is already selected manually, keypad Enter should add it even after focus moved to keypad.
            if (ViewModel?.SelectedProduct != null)
            {
                HandleProductComboEnter(ProductComboBox);
                return;
            }

            // Generic Enter behavior for other fields: commit and move to next field.
            if (targetTextBox != null)
            {
                targetTextBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                targetTextBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                return;
            }

            // Nothing targeted; keep focus on barcode input for next scan.
            FocusControl(BarcodeTextBox);
        }
        private void HandleKeypadInput(string value)
        {
            // 1. Try to append to textbox target (focused or last-focused)
            var targetTextBox = GetTargetTextBoxForKeypad();
            if (targetTextBox != null)
            {
                if (targetTextBox == CardReferenceNumberTextBox)
                {
                    if (!IsDigitsOnly(value) || WouldExceedMaxLength(targetTextBox, value, 8))
                        return;
                }

                int caret = targetTextBox.CaretIndex;
                targetTextBox.Text = targetTextBox.Text.Insert(caret, value);
                targetTextBox.CaretIndex = caret + value.Length; // Move cursor forward
                targetTextBox.Focus();
                targetTextBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                return;
            }

            // 2. Fallback: If nothing is focused, and we are in Cash Mode, type directly into "Customer Gave"
            if (ViewModel?.IsPaymentTypeCash == true)
            {
                decimal current = ViewModel.CustomerGaveAmount;
                string currentStr = current == 0 ? "" : current.ToString("0.##"); // avoid "05" issue

                // Prevent double decimals
                if (value == "." && currentStr.Contains(".")) return;

                string newStr = currentStr + value;
                if (decimal.TryParse(newStr, out decimal newAmount))
                {
                    ViewModel.CustomerGaveAmount = newAmount;
                }
            }
        }
        private TextBox GetTargetTextBoxForKeypad()
        {
            if (Keyboard.FocusedElement is TextBox focusedTextBox)
            {
                return focusedTextBox;
            }

            if (_lastFocusedTextBox != null && _lastFocusedTextBox.IsVisible && _lastFocusedTextBox.IsEnabled)
            {
                return _lastFocusedTextBox;
            }

            return null;
        }

        private static bool IsDigitsOnly(string text)
        {
            return !string.IsNullOrEmpty(text) && text.All(IsAsciiDigit);
        }

        private static bool WouldExceedMaxLength(TextBox textBox, string value, int maxLength)
        {
            if (textBox == null || value == null)
                return false;

            return textBox.Text.Length - textBox.SelectionLength + value.Length > maxLength;
        }

        private static bool IsAsciiDigit(char value)
        {
            return value >= '0' && value <= '9';
        }

        private static readonly Regex NonDecimalAmountCharacters = new Regex("[^0-9.]+", RegexOptions.Compiled);
        private static readonly Regex NonAlphanumericCharacters = new Regex("[^a-zA-Z0-9]+", RegexOptions.Compiled);

        private static bool IsDecimalAmountInput(string text)
        {
            return !string.IsNullOrEmpty(text) && !NonDecimalAmountCharacters.IsMatch(text);
        }

        private static bool IsAlphanumericOnly(string text)
        {
            return !string.IsNullOrEmpty(text) && !NonAlphanumericCharacters.IsMatch(text);
        }

        private static void ApplyBackspaceToTextBox(TextBox textBox)
        {
            if (textBox == null) return;

            var text = textBox.Text ?? string.Empty;
            int selectionStart = textBox.SelectionStart;
            int selectionLength = textBox.SelectionLength;

            if (selectionLength > 0)
            {
                textBox.Text = text.Remove(selectionStart, selectionLength);
                textBox.CaretIndex = selectionStart;
            }
            else if (selectionStart > 0)
            {
                textBox.Text = text.Remove(selectionStart - 1, 1);
                textBox.CaretIndex = selectionStart - 1;
            }

            textBox.Focus();
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
        #endregion

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
