using System;
using System.Windows.Input;
using PointOfSale.UI.Commands;

namespace PointOfSale.UI.ViewModels.Purchasing
{
    /// <summary>Asks for the reason before a purchase order or GRN is cancelled.</summary>
    public class CancelDocumentDialogViewModel : BaseViewModel
    {
        private string _documentName;
        private string _reason;

        public CancelDocumentDialogViewModel()
        {
            ConfirmCommand = new RelayCommand(_ => RequestClose?.Invoke(true), _ => !string.IsNullOrWhiteSpace(Reason));
            CloseCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
        }

        public event Action<bool> RequestClose;

        public ICommand ConfirmCommand { get; }
        public ICommand CloseCommand { get; }

        public string Title => $"Cancel {_documentName}";

        public string Reason
        {
            get => _reason;
            set
            {
                if (SetProperty(ref _reason, value))
                    (ConfirmCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }

        public void Initialize(string documentType, string documentNumber)
        {
            _documentName = $"{documentType} {documentNumber}";
            OnPropertyChanged(nameof(Title));
        }
    }
}
