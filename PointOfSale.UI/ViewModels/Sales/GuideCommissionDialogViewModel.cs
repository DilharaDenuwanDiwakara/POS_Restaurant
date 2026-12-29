using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Views.Sales.Dialogs;

namespace PointOfSale.UI.ViewModels.Sales
{
    public class GuideCommissionDialogViewModel : BaseViewModel
    {
        private readonly IGuideRepository _guideRepository;
        private readonly IServiceProvider _serviceProvider;
        private decimal _commissionPercent;
        private decimal _eligibleBase;
        private string _guideReferenceNote;
        private Guide _selectedGuide;
        private string _informationMessage;
        private string _errorMessage;

        public GuideCommissionDialogViewModel(
            IGuideRepository guideRepository,
            IServiceProvider serviceProvider)
        {
            _guideRepository = guideRepository ?? throw new ArgumentNullException(nameof(guideRepository));
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            ApplyPresetCommand = new RelayCommand(ApplyPreset);
            SaveCommand = new RelayCommand(_ => Save());
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
            AddGuideCommand = new AsyncRelayCommand(async _ => await AddGuideAsync());
        }

        public ObservableCollection<Guide> Guides { get; } = new ObservableCollection<Guide>();

        public decimal CommissionPercent
        {
            get => _commissionPercent;
            set
            {
                var normalized = value < 0m ? 0m : value > 100m ? 100m : value;
                if (SetProperty(ref _commissionPercent, normalized))
                {
                    OnPropertyChanged(nameof(CommissionAmount));
                    OnPropertyChanged(nameof(PayableLabel));
                    ErrorMessage = string.Empty;
                }
            }
        }

        public decimal EligibleBase
        {
            get => _eligibleBase;
            private set
            {
                if (SetProperty(ref _eligibleBase, value))
                {
                    OnPropertyChanged(nameof(EligibleBaseLabel));
                    OnPropertyChanged(nameof(CommissionAmount));
                    OnPropertyChanged(nameof(PayableLabel));
                }
            }
        }

        public decimal CommissionAmount => CommissionPercent <= 0m
            ? 0m
            : Math.Round(EligibleBase * (CommissionPercent / 100m), 2, MidpointRounding.AwayFromZero);

        public string EligibleBaseLabel => $"Eligible base (NET AMOUNT): Rs. {EligibleBase:N2}";
        public string PayableLabel => $"Payable: Rs. {CommissionAmount:N2} — Not deducted from bill";

        public Guide SelectedGuide
        {
            get => _selectedGuide;
            set => SetProperty(ref _selectedGuide, value);
        }

        public string GuideReferenceNote
        {
            get => _guideReferenceNote;
            set
            {
                var normalized = value != null && value.Length > 200 ? value.Substring(0, 200) : value;
                if (SetProperty(ref _guideReferenceNote, normalized))
                    ErrorMessage = string.Empty;
            }
        }

        public string InformationMessage
        {
            get => _informationMessage;
            private set => SetProperty(ref _informationMessage, value);
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetProperty(ref _errorMessage, value);
        }

        public ICommand ApplyPresetCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand AddGuideCommand { get; }
        public event Action<bool> RequestClose;

        public async Task InitializeAsync(
            decimal eligibleBase,
            decimal commissionPercent,
            int? selectedGuideId,
            string guideReferenceNote,
            bool willClearBillDiscount)
        {
            EligibleBase = eligibleBase;
            CommissionPercent = commissionPercent;
            GuideReferenceNote = guideReferenceNote;
            InformationMessage = willClearBillDiscount
                ? "Saving a commission will clear and lock BILL DISCOUNT %."
                : "Commission is accrued as PENDING and is not deducted from this bill.";

            Guides.Clear();
            foreach (var guide in await _guideRepository.GetActiveAsync())
                Guides.Add(guide);
            SelectedGuide = selectedGuideId.HasValue
                ? Guides.FirstOrDefault(x => x.Id == selectedGuideId.Value)
                : null;
        }

        private void ApplyPreset(object value)
        {
            if (decimal.TryParse(Convert.ToString(value), out var percent))
                CommissionPercent = percent;
        }

        private void Save()
        {
            if (CommissionPercent > 0m && SelectedGuide == null && string.IsNullOrWhiteSpace(GuideReferenceNote))
            {
                ErrorMessage = "Select a guide or enter a short Guide Note / Ref.";
                return;
            }

            RequestClose?.Invoke(true);
        }

        public enum KeyboardSubmitResult { Closed, InvalidCommission, NeedGuideOrNote }

        /// <summary>
        /// Enter-key flow. Errors only appear once Enter has been pressed; any edit clears them.
        /// </summary>
        public KeyboardSubmitResult SubmitFromKeyboard(bool commissionInputValid)
        {
            if (!commissionInputValid)
            {
                ErrorMessage = "Enter a commission % between 0 and 100.";
                return KeyboardSubmitResult.InvalidCommission;
            }

            if (CommissionPercent > 0m && SelectedGuide == null && string.IsNullOrWhiteSpace(GuideReferenceNote))
            {
                ErrorMessage = "Select a guide or enter a short Guide Note / Ref.";
                return KeyboardSubmitResult.NeedGuideOrNote;
            }

            RequestClose?.Invoke(true);
            return KeyboardSubmitResult.Closed;
        }

        private async Task AddGuideAsync()
        {
            var quickAddViewModel = _serviceProvider.GetRequiredService<GuideQuickAddViewModel>();
            var window = new GuideQuickAddWindow { DataContext = quickAddViewModel };
            quickAddViewModel.RequestClose += result => window.DialogResult = result;
            window.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive);
            if (window.ShowDialog() != true)
                return;

            Guides.Clear();
            foreach (var guide in await _guideRepository.GetActiveAsync())
                Guides.Add(guide);
            SelectedGuide = Guides.FirstOrDefault(x => x.Id == quickAddViewModel.CreatedGuideId);
        }
    }
}
