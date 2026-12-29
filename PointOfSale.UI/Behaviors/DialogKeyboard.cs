using System;
using System.Linq;
using System.Windows;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PointOfSale.UI.Behaviors
{
    /// <summary>Implemented by the POS screen so closing dialogs can hand focus back to the search box.</summary>
    public interface ISearchFocusReturn
    {
        void FocusSearch();
    }

    /// <summary>
    /// Shared keyboard behaviour for dialogs: first field focused on open, Enter confirms
    /// (via the IsDefault button), Esc cancels, Tab cycles inside the dialog, repeated Enter
    /// is ignored, and focus returns to the POS search box on close.
    /// </summary>
    public static class DialogKeyboard
    {
        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(DialogKeyboard),
                new PropertyMetadata(false, OnIsEnabledChanged));

        private static readonly DependencyProperty AttachedProperty =
            DependencyProperty.RegisterAttached("Attached", typeof(bool), typeof(DialogKeyboard), new PropertyMetadata(false));

        public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Window window && (bool)e.NewValue)
                Attach(window, true);
        }

        public static void Attach(Window window, bool handleEnter = true)
        {
            if (window == null || (bool)window.GetValue(AttachedProperty))
                return;

            window.SetValue(AttachedProperty, true);
            window.SetValue(KeyboardNavigation.TabNavigationProperty, KeyboardNavigationMode.Cycle);
            window.SetValue(KeyboardNavigation.ControlTabNavigationProperty, KeyboardNavigationMode.Cycle);

            window.Loaded += (s, e) => window.Dispatcher.BeginInvoke(new Action(() => FocusFirst(window)), DispatcherPriority.Input);
            window.PreviewKeyDown += (s, e) => OnPreviewKeyDown(window, e, handleEnter);

            Window owner = null;
            window.Closing += (s, e) => owner = window.Owner;
            window.Closed += (s, e) => ReturnFocus(owner);
        }

        private static void FocusFirst(Window window)
        {
            if (!window.IsVisible) return;

            var current = Keyboard.FocusedElement as DependencyObject;
            if (current != null && !ReferenceEquals(current, window) && IsInside(window, current))
                return; // the dialog already placed focus itself

            window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            SelectAllIfText(Keyboard.FocusedElement);
        }

        private static void ReturnFocus(Window owner)
        {
            // A dialog opened from another dialog must not pull focus away from its parent.
            if (owner != null && (bool)owner.GetValue(AttachedProperty))
                return;

            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var target in Application.Current.Windows.OfType<ISearchFocusReturn>().ToList())
                    target.FocusSearch();
            }), DispatcherPriority.Input);
        }

        private static void OnPreviewKeyDown(Window window, KeyEventArgs e, bool handleEnter)
        {
            if (e.Handled) return;

            var focused = Keyboard.FocusedElement as DependencyObject;

            if (e.Key == Key.Escape)
            {
                if (focused is ComboBox combo && combo.IsDropDownOpen) return;
                if (FindButton(window, b => b.IsCancel && b.IsEnabled && b.IsVisible) != null) return; // button handles it

                e.Handled = true;
                try { window.DialogResult = false; }
                catch (InvalidOperationException) { window.Close(); }
                return;
            }

            if (e.Key != Key.Enter && e.Key != Key.Return) return;

            if (e.IsRepeat)
            {
                e.Handled = true; // never confirm twice from a held key
                return;
            }

            if (!handleEnter) return;
            if (focused is Button || focused is ButtonBase) return;
            if (focused is TextBox tb && tb.AcceptsReturn) return;
            if (focused is ComboBox cb && cb.IsDropDownOpen) return;
            if (focused is DataGrid || focused is DataGridCell || focused is ListBoxItem) return;
            if (focused is UIElement ui && ui.InputBindings.OfType<KeyBinding>().Any(k => k.Key == Key.Enter)) return;

            var defaultButton = FindButton(window, b => b.IsDefault && b.IsEnabled && b.IsVisible);
            if (defaultButton == null) return;

            if (focused is TextBox box)
                box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            if (focused is FrameworkElement fe && Validation.GetHasError(fe)) return;

            if (defaultButton.Command != null && !defaultButton.Command.CanExecute(defaultButton.CommandParameter))
                return; // let the dialog's own Enter handling (e.g. move to next field) continue

            e.Handled = true;
            // Same path as a mouse click: raises Click and runs the button's Command.
            typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(defaultButton, null);
        }

        private static void SelectAllIfText(IInputElement element)
        {
            if (element is TextBox tb) tb.SelectAll();
        }

        private static bool IsInside(DependencyObject root, DependencyObject node)
        {
            while (node != null)
            {
                if (ReferenceEquals(node, root)) return true;
                node = node is Visual || node is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        private static Button FindButton(DependencyObject root, Func<Button, bool> predicate)
        {
            if (root == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Button b && predicate(b)) return b;
                var found = FindButton(child, predicate);
                if (found != null) return found;
            }
            return null;
        }
    }
}
