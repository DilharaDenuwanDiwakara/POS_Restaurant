using System.ComponentModel;
using System.Windows;
using PointOfSale.UI.ViewModels.Shell;

namespace PointOfSale.UI.Views.Shell
{
    /// <summary>
    /// Interaction logic for MainView.xaml
    /// </summary>
    public partial class MainView : Window
    {
        public MainView()
        {
            InitializeComponent();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (DataContext is MainViewModel viewModel && !viewModel.ConfirmClose())
                e.Cancel = true;

            base.OnClosing(e);
        }
    }
}
