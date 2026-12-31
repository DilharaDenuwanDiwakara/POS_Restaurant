using System.Windows;
using System.Windows.Input;

namespace PointOfSale.UI.Views.Inventory.Dialogs
{
    public partial class ProvisioningConfirmWindow : Window
    {
        public ProvisioningConfirmWindow()
        {
            InitializeComponent();
            // Focus Confirm, so Enter confirms. Held-key repeats are swallowed by DialogKeyboard.
            Loaded += (s, e) => Keyboard.Focus(ConfirmButton);
        }

        private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
