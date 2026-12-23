using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Models.Sales;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Views.Sales.Dialogs;

namespace PointOfSale.UI.ViewModels.Sales
{
    public partial class SalesViewModel
    {
        private decimal _guideCommissionPercent;
        private decimal _guideCommissionAmount;
        private string _guideReferenceNote;
        private Guide _selectedGuide;

        public ObservableCollection<Guide> Guides { get; } = new ObservableCollection<Guide>();

        public decimal GuideCommissionPercent
        {
            get => _guideCommissionPercent;
            set
            {
                var normalized = value < 0m ? 0m : value > 100m ? 100m : value;
                if (normalized > 0m && HasBlockingGuideCommissionDiscount())
                {
                    PaymentErrorMessage = "Remove the applied promotion, discount code, or loyalty redemption before enabling guide commission.";
                    OnPropertyChanged(nameof(GuideCommissionPercent));
                    return;
                }

                ApplyGuideCommission(normalized, SelectedGuide, GuideReferenceNote);
            }
        }

        public decimal GuideCommissionAmount
        {
            get => _guideCommissionAmount;
            private set => SetProperty(ref _guideCommissionAmount, value);
        }

        public string GuideReferenceNote
        {
            get => _guideReferenceNote;
            private set
            {
                var normalized = value != null && value.Length > 200 ? value.Substring(0, 200) : value;
                if (SetProperty(ref _guideReferenceNote, normalized))
                    OnPropertyChanged(nameof(GuideCommissionChipText));
            }
        }

        public Guide SelectedGuide
        {
            get => _selectedGuide;
            private set
            {
                if (SetProperty(ref _selectedGuide, value))
                    OnPropertyChanged(nameof(GuideCommissionChipText));
            }
        }

        public bool IsGuideCommissionActive => GuideCommissionPercent > 0m;
        public string GuideCommissionBaseLabel => $"Eligible base (NET AMOUNT): Rs. {NetAmount:N2}";
        public string GuideCommissionPayableLabel => $"Payable: Rs. {GuideCommissionAmount:N2} — Not deducted from bill";
        public string GuideCommissionChipText
        {
            get
            {
                var reference = SelectedGuide?.Name;
                if (string.IsNullOrWhiteSpace(reference))
                    reference = GuideReferenceNote;
                if (!string.IsNullOrWhiteSpace(reference) && reference.Length > 28)
                    reference = reference.Substring(0, 28) + "…";

                return string.IsNullOrWhiteSpace(reference)
                    ? $"Guide: {GuideCommissionPercent:0.##}% (Rs. {GuideCommissionAmount:N2})"
                    : $"Guide: {GuideCommissionPercent:0.##}% (Rs. {GuideCommissionAmount:N2}) • {reference}";
            }
        }

        public ICommand OpenGuideCommissionCommand { get; private set; }
        public ICommand ClearGuideCommissionCommand { get; private set; }

        private void InitializeGuideCommissionCommands()
        {
            OpenGuideCommissionCommand = new AsyncRelayCommand(
                async _ => await OpenGuideCommissionDialogAsync(),
                _ => !IsProcessing);
            ClearGuideCommissionCommand = new RelayCommand(
                _ => ResetGuideCommission(),
                _ => IsGuideCommissionActive);
        }

        private async Task LoadGuidesAsync()
        {
            if (_guideRepository == null)
                return;

            var selectedId = SelectedGuide?.Id;
            var guides = await _guideRepository.GetActiveAsync();
            Guides.Clear();
            foreach (var guide in guides)
                Guides.Add(guide);
            SelectedGuide = selectedId.HasValue ? Guides.FirstOrDefault(x => x.Id == selectedId.Value) : null;
        }

        private async Task OpenGuideCommissionDialogAsync()
        {
            if (HasBlockingGuideCommissionDiscount() && !IsGuideCommissionActive)
            {
                MessageBox.Show(
                    "Remove the applied promotion, discount code, automatic bill discount, or loyalty redemption before adding guide commission.",
                    "Guide Commission",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                var viewModel = _serviceProvider.GetRequiredService<GuideCommissionDialogViewModel>();
                await viewModel.InitializeAsync(
                    NetAmount,
                    GuideCommissionPercent,
                    SelectedGuide?.Id,
                    GuideReferenceNote,
                    LineDiscountPercent > 0m);

                var window = new GuideCommissionDialogWindow { DataContext = viewModel };
                viewModel.RequestClose += result => window.DialogResult = result;
                window.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive);
                if (window.ShowDialog() != true)
                    return;

                ApplyGuideCommission(
                    viewModel.CommissionPercent,
                    viewModel.SelectedGuide,
                    viewModel.GuideReferenceNote);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unable to edit guide commission: {ex.Message}", "Guide Commission", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ApplyGuideCommission(decimal percent, Guide guide, string note)
        {
            var normalized = percent < 0m ? 0m : percent > 100m ? 100m : percent;
            if (normalized <= 0m)
            {
                ResetGuideCommission();
                return;
            }

            if (HasBlockingGuideCommissionDiscount())
                throw new InvalidOperationException("Remove the applied promotion, discount code, automatic bill discount, or loyalty redemption first.");
            if (guide == null && string.IsNullOrWhiteSpace(note))
                throw new InvalidOperationException("Select a guide or enter a short Guide Note / Ref.");

            var clearedManualDiscount = _lineDiscountPercent > 0m;
            if (clearedManualDiscount)
            {
                _lineDiscountPercent = 0m;
                OnPropertyChanged(nameof(LineDiscountPercent));
            }

            _guideCommissionPercent = normalized;
            _selectedGuide = guide;
            _guideReferenceNote = string.IsNullOrWhiteSpace(note) ? string.Empty : note.Trim();
            OnPropertyChanged(nameof(GuideCommissionPercent));
            OnPropertyChanged(nameof(SelectedGuide));
            OnPropertyChanged(nameof(GuideReferenceNote));
            NotifyGuideCommissionState();
            CalculateTotals();

            PaymentErrorMessage = clearedManualDiscount
                ? "BILL DISCOUNT % was cleared. Guide commission will be accrued as PENDING on settle."
                : string.Empty;
            RaiseSaveCommandState();
        }

        private bool HasBlockingGuideCommissionDiscount()
        {
            return HasBankPromotion ||
                   _appliedDiscountValidation != null ||
                   _autoBillDiscountAmount > 0m ||
                   AppliedLoyaltyPoints > 0;
        }

        private void RecalculateGuideCommission()
        {
            GuideCommissionAmount = IsGuideCommissionActive
                ? Math.Round(NetAmount * (GuideCommissionPercent / 100m), 2, MidpointRounding.AwayFromZero)
                : 0m;
            OnPropertyChanged(nameof(GuideCommissionBaseLabel));
            OnPropertyChanged(nameof(GuideCommissionPayableLabel));
            OnPropertyChanged(nameof(GuideCommissionChipText));
        }

        private void NotifyGuideCommissionState()
        {
            OnPropertyChanged(nameof(IsGuideCommissionActive));
            OnPropertyChanged(nameof(IsDiscountEnabled));
            OnPropertyChanged(nameof(GuideCommissionBaseLabel));
            OnPropertyChanged(nameof(GuideCommissionPayableLabel));
            OnPropertyChanged(nameof(GuideCommissionChipText));
            (ClearGuideCommissionCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }

        private void ResetGuideCommission()
        {
            _guideCommissionPercent = 0m;
            _guideCommissionAmount = 0m;
            _guideReferenceNote = string.Empty;
            _selectedGuide = null;
            OnPropertyChanged(nameof(GuideCommissionPercent));
            OnPropertyChanged(nameof(GuideCommissionAmount));
            OnPropertyChanged(nameof(GuideReferenceNote));
            OnPropertyChanged(nameof(SelectedGuide));
            NotifyGuideCommissionState();
            CalculateTotals();
            RaiseSaveCommandState();
        }

        private void ValidateGuideCommissionForSave()
        {
            if (!IsGuideCommissionActive)
                return;
            if (BillDiscount > 0m)
                throw new InvalidOperationException("A sale cannot have both a bill discount and a guide commission.");
            if (SelectedGuide == null && string.IsNullOrWhiteSpace(GuideReferenceNote))
                throw new InvalidOperationException("Select a guide or enter a short guide note/reference.");
        }

        private GuideCommissionAccrualRequestDto BuildGuideCommissionRequest()
        {
            if (!IsGuideCommissionActive)
                return null;

            return new GuideCommissionAccrualRequestDto
            {
                GuideId = SelectedGuide?.Id,
                GuideReferenceNote = string.IsNullOrWhiteSpace(GuideReferenceNote) ? null : GuideReferenceNote.Trim(),
                BranchId = CurrentUser.BranchId,
                CommissionPercent = GuideCommissionPercent,
                EligibleBase = NetAmount
            };
        }
    }
}
