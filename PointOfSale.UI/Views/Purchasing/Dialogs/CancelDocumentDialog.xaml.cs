using System.Windows;
using PointOfSale.UI.ViewModels.Purchasing;

namespace PointOfSale.UI.Views.Purchasing.Dialogs
{
    public partial class CancelDocumentDialog : Window
    {
        public CancelDocumentDialog()
        {
            InitializeComponent();
            DataContextChanged += (sender, args) =>
            {
                if (args.OldValue is CancelDocumentDialogViewModel oldVm)
                    oldVm.RequestClose -= OnRequestClose;
                if (args.NewValue is CancelDocumentDialogViewModel newVm)
                    newVm.RequestClose += OnRequestClose;
            };
            Loaded += (sender, args) => ReasonTextBox.Focus();
        }

        private void OnRequestClose(bool result)
        {
            DialogResult = result;
        }
    }
}
