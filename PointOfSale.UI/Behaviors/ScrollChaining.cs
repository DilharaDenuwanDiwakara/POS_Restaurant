using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PointOfSale.UI.Behaviors
{
    /// <summary>
    /// Lets a ScrollViewer nested in a scrolling page hand the mouse wheel to the page once it
    /// cannot scroll any further in that direction (a ScrollViewer otherwise swallows it).
    /// </summary>
    public static class ScrollChaining
    {
        public static readonly DependencyProperty PassWheelToParentProperty =
            DependencyProperty.RegisterAttached(
                "PassWheelToParent",
                typeof(bool),
                typeof(ScrollChaining),
                new PropertyMetadata(false, OnPassWheelToParentChanged));

        public static bool GetPassWheelToParent(DependencyObject element) =>
            (bool)element.GetValue(PassWheelToParentProperty);

        public static void SetPassWheelToParent(DependencyObject element, bool value) =>
            element.SetValue(PassWheelToParentProperty, value);

        private static void OnPassWheelToParentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is ScrollViewer viewer))
                return;

            viewer.PreviewMouseWheel -= OnPreviewMouseWheel;
            if ((bool)e.NewValue)
                viewer.PreviewMouseWheel += OnPreviewMouseWheel;
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var viewer = (ScrollViewer)sender;
            var atTop = e.Delta > 0 && viewer.VerticalOffset <= 0;
            var atBottom = e.Delta < 0 && viewer.VerticalOffset >= viewer.ScrollableHeight;
            if (!atTop && !atBottom)
                return;

            if (!(VisualTreeHelper.GetParent(viewer) is UIElement parent))
                return;

            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = viewer
            });
        }
    }
}
