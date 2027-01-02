using System;
using System.Data.SqlClient;
using System.Windows;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.UI.ViewModels.Purchasing
{
    internal static class PurchasingCancellation
    {
        public const string PurchaseOrderPermission = "PURCHASING_PO_CANCEL";
        public const string GoodsReceiveNotePermission = "PURCHASING_GRN_CANCEL";

        /// <summary>Returns the entered reason, or null when the user closes the dialog.</summary>
        public static string AskReason(IDialogService dialogService, string documentType, string documentNumber)
        {
            var confirmed = dialogService.ShowDialog<CancelDocumentDialogViewModel>(
                dialog => dialog.Initialize(documentType, documentNumber), out var viewModel);

            return confirmed == true ? viewModel.Reason.Trim() : null;
        }

        /// <summary>
        /// Shows the database message for the cancellation rules (errors 50101-50108).
        /// Returns false for any other error, so the caller can report it as before.
        /// </summary>
        public static bool TryShowRuleError(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sql && sql.Number >= 50101 && sql.Number <= 50108)
                {
                    MessageBox.Show(sql.Message, "Purchasing", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return true;
                }
            }

            return false;
        }
    }
}
