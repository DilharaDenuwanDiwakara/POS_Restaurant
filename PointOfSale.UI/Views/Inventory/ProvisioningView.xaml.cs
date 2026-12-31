using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PointOfSale.Core.Models.Inventory;
using PointOfSale.UI.ViewModels.Inventory;

namespace PointOfSale.UI.Views.Inventory
{
    /// <summary>Keyboard and focus handling only; all rules live in ProvisioningViewModel.</summary>
    public partial class ProvisioningView : UserControl
    {
        private Window _window;

        public ProvisioningView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private ProvisioningViewModel ViewModel => DataContext as ProvisioningViewModel;

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // Listen on the window so F2 etc. work even when focus is on the sidebar.
            OnUnloaded(sender, e);
            _window = Window.GetWindow(this);
            if (_window != null) _window.PreviewKeyDown += OnWindowKeyDown;
            FocusLater(() => InputProductCombo);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_window != null) _window.PreviewKeyDown -= OnWindowKeyDown;
            _window = null;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            // EntryRoot is not visible while the Yield analysis tab is selected.
            var vm = ViewModel;
            if (e.Handled || vm == null || vm.IsSaving || !EntryRoot.IsVisible) return;

            var modifiers = Keyboard.Modifiers;
            var isEnter = e.Key == Key.Enter;

            if (e.Key == Key.F2 && modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                Focus(InputProductCombo);
            }
            else if (e.Key == Key.Insert && modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat) AddLineAndFocus();
            }
            else if (e.Key == Key.Delete && modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat) RemoveFocusedLine();
            }
            else if (isEnter && modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat && vm.ProcessProvisioningCommand.CanExecute(null)) vm.ProcessProvisioningCommand.Execute(null);
            }
            else if (e.Key == Key.N && modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat) vm.ClearCommand.Execute(null);
            }
            else if (isEnter && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
            {
                MoveField(e, modifiers == ModifierKeys.Shift);
            }
        }

        private void MoveField(KeyEventArgs e, bool backwards)
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused == null || focused is ButtonBase && !(focused is CheckBox)) return; // buttons keep Enter

            var fields = Fields(EntryRoot).ToList();
            var index = fields.FindIndex(field => IsInside(field, focused));
            if (index < 0) return;

            var combo = fields[index] as ComboBox;
            if (combo != null && combo.IsDropDownOpen) return; // Enter picks the highlighted item

            e.Handled = true;
            if (e.IsRepeat) return;

            var next = index + (backwards ? -1 : 1);
            var lines = ViewModel.OutputLines;
            var line = LineOf(fields[index]);

            var isLastCellOfLastRow = !backwards && line != null && lines.LastOrDefault() == line
                && (next >= fields.Count || LineOf(fields[next]) != line);

            if (isLastCellOfLastRow)
                AddLineAndFocus();
            else if (next >= 0 && next < fields.Count)
                Focus(fields[next]);
        }

        private void AddLineAndFocus()
        {
            ViewModel.AddOutputLineCommand.Execute(null);
            FocusLineLater(ViewModel.OutputLines.LastOrDefault());
        }

        private void RemoveFocusedLine()
        {
            var line = LineOf(Keyboard.FocusedElement as DependencyObject);
            if (line == null) return; // never delete a row the user is not on

            var index = ViewModel.OutputLines.IndexOf(line);
            ViewModel.RemoveOutputLineCommand.Execute(line);

            var lines = ViewModel.OutputLines;
            if (lines.Count > 0) FocusLineLater(lines[Math.Min(index, lines.Count - 1)]);
            else FocusLater(() => AddLineButton);
        }

        private void AddOutputButton_Click(object sender, RoutedEventArgs e)
        {
            // The button's command has already added the line.
            FocusLineLater(ViewModel?.OutputLines.LastOrDefault());
        }

        private void FocusLineLater(ProvisioningOutputModel line)
        {
            if (line == null) return;

            FocusLater(() =>
            {
                var row = OutputItems.ItemContainerGenerator.ContainerFromItem(line) as FrameworkElement;
                return row == null ? null : Fields(row).FirstOrDefault();
            });
        }

        private void FocusLater(Func<Control> target)
        {
            Dispatcher.BeginInvoke(new Action(() => Focus(target())), DispatcherPriority.Input);
        }

        private static void Focus(Control control)
        {
            if (control == null) return;

            var combo = control as ComboBox;
            if (combo != null && combo.IsEditable)
            {
                combo.ApplyTemplate();
                var editor = combo.Template?.FindName("PART_EditableTextBox", combo) as TextBox;
                if (editor != null)
                {
                    Keyboard.Focus(editor);
                    editor.SelectAll();
                    return;
                }
            }

            Keyboard.Focus(control);
            (control as TextBox)?.SelectAll();
            control.BringIntoView();
        }

        /// <summary>Editable fields in reading order.</summary>
        private static IEnumerable<Control> Fields(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var control = child as Control;

                if (control is ComboBox || control is TextBox || control is CheckBox)
                {
                    // The shared ComboBox style focuses the inner text box, so IsTabStop is false on the combo itself.
                    if (control.IsVisible && control.IsEnabled && (control is ComboBox || control.IsTabStop)) yield return control;
                    continue;
                }

                foreach (var field in Fields(child)) yield return field;
            }
        }

        private static bool IsInside(DependencyObject parent, DependencyObject node)
        {
            while (node != null)
            {
                if (ReferenceEquals(node, parent)) return true;
                node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }

            return false;
        }

        private static ProvisioningOutputModel LineOf(DependencyObject element)
        {
            // A dropdown item's DataContext is a product or unit, so walk up to the row.
            while (element != null)
            {
                var line = (element as FrameworkElement)?.DataContext as ProvisioningOutputModel;
                if (line != null) return line;
                element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }

            return null;
        }

        private void NumberBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

        /// <summary>Formats a valid number on leaving the box; anything else stays for validation to report.</summary>
        private void NumberBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var box = (TextBox)sender;
            var decimals = int.Parse((string)box.Tag, CultureInfo.InvariantCulture);
            decimal value;

            if (decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                && Math.Round(value, decimals) == value)
            {
                box.Text = value.ToString("N" + decimals, CultureInfo.CurrentCulture);
            }
        }

        /// <summary>Text that matches no product must not leave the previous product silently selected.</summary>
        private void OutputProduct_FocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            var combo = (ComboBox)sender;
            var line = combo.DataContext as ProvisioningOutputModel;
            if ((bool)e.NewValue || combo.IsDropDownOpen || line == null || combo.SelectedItem != null) return;

            combo.Text = string.Empty;
            line.OutputProductId = 0;
        }
    }
}
