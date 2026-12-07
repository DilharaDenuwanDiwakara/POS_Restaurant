using System.Windows;
using System.Windows.Controls;
using PointOfSale.UI.ViewModels.Security;

namespace PointOfSale.UI.Views.Security.Dialogs
{
    public partial class DatabaseConnectionSetupWindow : Window
    {
        public DatabaseConnectionSetupWindow()
        {
            InitializeComponent();

            DataContextChanged += (s, e) =>
            {
                if (e.OldValue is DatabaseConnectionSetupViewModel oldVm) oldVm.RequestClose -= OnRequestClose;
                if (e.NewValue is DatabaseConnectionSetupViewModel newVm) newVm.RequestClose += OnRequestClose;
            };
        }

        private void OnRequestClose(bool result)
        {
            PasswordBox.Clear();
            DialogResult = result;
            Close();
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is DatabaseConnectionSetupViewModel vm)
                vm.SetPassword(((PasswordBox)sender).SecurePassword);
        }
    }
}
