using System.Windows;
using System.Windows.Controls;
using PointOfSale.UI.ViewModels.Settings;

namespace PointOfSale.UI.Views.Security.Dialogs
{
    public partial class CloudStorageSetupWindow : Window
    {
        public CloudStorageSetupWindow()
        {
            InitializeComponent();

            DataContextChanged += (s, e) =>
            {
                if (e.OldValue is CloudStorageSetupViewModel oldVm) oldVm.RequestClose -= OnRequestClose;
                if (e.NewValue is CloudStorageSetupViewModel newVm) newVm.RequestClose += OnRequestClose;
            };

            Closed += (s, e) =>
            {
                SecretBox.Clear();
                (DataContext as CloudStorageSetupViewModel)?.ClearSecret();
            };
        }

        private void OnRequestClose(bool result)
        {
            DialogResult = result;
            Close();
        }

        private void SecretBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is CloudStorageSetupViewModel vm)
                vm.SetSecret(((PasswordBox)sender).SecurePassword);
        }
    }
}
