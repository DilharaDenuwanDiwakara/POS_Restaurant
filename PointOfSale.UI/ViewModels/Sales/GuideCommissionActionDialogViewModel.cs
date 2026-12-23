using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Views.Sales.Dialogs;

namespace PointOfSale.UI.ViewModels.Sales
{
    public enum GuideCommissionActionMode
    {
        LinkGuide,
        PayCash,
        BankDeposit,
        ItemOffset
    }

    /// <summary>
    /// One dialog for every Guide Commission action: link a guide, cash voucher, bank deposit, item offset.
    /// It performs the save itself and stays open (showing ErrorMessage) if the stored procedure rejects it.
    /// </summary>
    public class GuideCommissionActionDialogViewModel : BaseViewModel
    {
        private readonly IGuideRepository _guideRepository;
        private readonly IUserSessionService _userSession;
        private readonly IServiceProvider _serviceProvider;

        private GuideCommissionQueueRowDto _row;
        private decimal _amount;
        private string _note;
        private string _bankReference;
        private bool _fromCashDrawer;
        private string _offsetInvoice;
        private GuideOffsetSaleDto _offsetSale;
        private Guide _selectedGuide;
        private string _dialogErrorMessage;
        private bool _isProcessing;

        public GuideCommissionActionDialogViewModel(
            IGuideRepository guideRepository,
            IUserSessionService userSession,
            IServiceProvider serviceProvider)
        {
            _guideRepository = guideRepository ?? throw new ArgumentNullException(nameof(guideRepository));
            _userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

            SaveCommand = new AsyncRelayCommand(async _ => await SaveAsync(), _ => !IsProcessing);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
            FindOffsetSaleCommand = new AsyncRelayCommand(async _ => await FindOffsetSaleAsync(), _ => !IsProcessing);
            AddGuideCommand = new AsyncRelayCommand(async _ => await AddGuideAsync(), _ => !IsProcessing);
        }

        public event Action<bool> RequestClose;

        public GuideCommissionActionMode Mode { get; private set; }
        public GuideCommissionSettleResultDto Result { get; private set; }
        public ObservableCollection<Guide> Guides { get; } = new ObservableCollection<Guide>();

        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand FindOffsetSaleCommand { get; }
        public ICommand AddGuideCommand { get; }

        public bool IsLinkMode => Mode == GuideCommissionActionMode.LinkGuide;
        public bool IsPaymentMode => !IsLinkMode;
        public bool IsCashMode => Mode == GuideCommissionActionMode.PayCash;
        public bool IsBankMode => Mode == GuideCommissionActionMode.BankDeposit;
        public bool IsOffsetMode => Mode == GuideCommissionActionMode.ItemOffset;

        public string Title
        {
            get
            {
                switch (Mode)
                {
                    case GuideCommissionActionMode.LinkGuide: return "Link / Register Guide";
                    case GuideCommissionActionMode.PayCash: return "Pay Cash Voucher";
                    case GuideCommissionActionMode.BankDeposit: return "Bank Deposit";
                    default: return "Tea / Item Offset";
                }
            }
        }

        public string SaveButtonText => IsLinkMode ? "Link Guide" : IsCashMode ? "Pay && Print" : "Settle";

        public string CommissionSummary => _row == null ? string.Empty
            : $"Invoice {_row.InvoiceNumber}   |   Guide: {_row.GuideDisplay}   |   Commission {_row.CommissionAmount:N2}   |   Settled {_row.SettledAmount:N2}   |   Remaining {_row.RemainingAmount:N2}";

        public decimal RemainingAmount => _row?.RemainingAmount ?? 0m;

        /// <summary>Remaining commission after this payment: for an item offset this is the cash/bank balance still due.</summary>
        public decimal BalanceAfter => Math.Max(0m, RemainingAmount - Amount);

        public string BalanceLabel => IsOffsetMode ? "Balance cash due after offset" : "Remaining after this payment";

        public bool NeedsCashDrawerShift => IsCashMode || (IsBankMode && FromCashDrawer);

        public string ShiftText => _userSession.CurrentShiftId.HasValue
            ? $"Shift #{_userSession.CurrentShiftId.Value} - reduces expected cash in Close Shift"
            : "No open shift for this session";

        public decimal Amount
        {
            get => _amount;
            set
            {
                if (SetProperty(ref _amount, value))
                {
                    OnPropertyChanged(nameof(BalanceAfter));
                    DialogErrorMessage = string.Empty;
                }
            }
        }

        public string Note { get => _note; set => SetProperty(ref _note, value); }
        public string BankReference { get => _bankReference; set => SetProperty(ref _bankReference, value); }

        public bool FromCashDrawer
        {
            get => _fromCashDrawer;
            set
            {
                if (SetProperty(ref _fromCashDrawer, value))
                    OnPropertyChanged(nameof(NeedsCashDrawerShift));
            }
        }

        public string OffsetInvoice { get => _offsetInvoice; set => SetProperty(ref _offsetInvoice, value); }

        public GuideOffsetSaleDto OffsetSale
        {
            get => _offsetSale;
            private set
            {
                if (SetProperty(ref _offsetSale, value))
                    OnPropertyChanged(nameof(OffsetSaleText));
            }
        }

        public string OffsetSaleText => OffsetSale == null ? string.Empty
            : $"{OffsetSale.InvoiceNumber}  |  {OffsetSale.SalesDate:dd/MM/yyyy HH:mm}  |  Net {OffsetSale.NetAmount:N2}  |  Available to offset {OffsetSale.AvailableAmount:N2}";

        public Guide SelectedGuide { get => _selectedGuide; set => SetProperty(ref _selectedGuide, value); }

        public string DialogErrorMessage { get => _dialogErrorMessage; set => SetProperty(ref _dialogErrorMessage, value); }

        public bool IsProcessing
        {
            get => _isProcessing;
            private set => SetProperty(ref _isProcessing, value);
        }

        public async Task InitializeAsync(GuideCommissionQueueRowDto row, GuideCommissionActionMode mode)
        {
            _row = row ?? throw new ArgumentNullException(nameof(row));
            Mode = mode;
            Amount = row.RemainingAmount; // defaults to the remaining commission
            Note = null;
            DialogErrorMessage = string.Empty;

            OnPropertyChanged(string.Empty);

            if (IsLinkMode)
            {
                try
                {
                    await ReloadGuidesAsync(null);
                }
                catch (Exception ex)
                {
                    DialogErrorMessage = ex.Message;
                }
            }
        }

        private async Task ReloadGuidesAsync(int? selectGuideId)
        {
            var guides = await _guideRepository.GetActiveAsync();
            Guides.Clear();
            foreach (var guide in guides)
                Guides.Add(guide);
            SelectedGuide = selectGuideId.HasValue ? Guides.FirstOrDefault(x => x.Id == selectGuideId.Value) : null;
        }

        private async Task AddGuideAsync()
        {
            var quickAdd = _serviceProvider.GetRequiredService<GuideQuickAddViewModel>();
            var window = new GuideQuickAddWindow { DataContext = quickAdd };
            quickAdd.RequestClose += result => window.DialogResult = result;
            window.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive);
            if (window.ShowDialog() != true)
                return;

            await ReloadGuidesAsync(quickAdd.CreatedGuideId);
        }

        private async Task FindOffsetSaleAsync()
        {
            DialogErrorMessage = string.Empty;
            OffsetSale = null;
            if (string.IsNullOrWhiteSpace(OffsetInvoice))
            {
                DialogErrorMessage = "Enter the invoice number of the tea / item sale.";
                return;
            }

            try
            {
                IsProcessing = true;
                var sale = await _guideRepository.FindOffsetSaleAsync(OffsetInvoice, _userSession.BranchId);
                if (sale == null)
                {
                    DialogErrorMessage = "No completed sale with that invoice number in this branch.";
                    return;
                }

                if (sale.SalesId == _row.SalesId)
                {
                    DialogErrorMessage = "The offset sale cannot be the sale that earned the commission.";
                    return;
                }

                if (sale.AvailableAmount <= 0m)
                {
                    DialogErrorMessage = "That sale has already been fully used for offsets.";
                    return;
                }

                OffsetSale = sale;
                Amount = Math.Min(sale.AvailableAmount, RemainingAmount);
            }
            catch (Exception ex)
            {
                DialogErrorMessage = ex.Message;
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private async Task SaveAsync()
        {
            DialogErrorMessage = string.Empty;
            try
            {
                if (IsLinkMode)
                {
                    if (SelectedGuide == null)
                    {
                        DialogErrorMessage = "Select a guide, or add a new one.";
                        return;
                    }

                    IsProcessing = true;
                    await _guideRepository.LinkGuideAsync(_row.Id, SelectedGuide.Id, _userSession.BranchId);
                    RequestClose?.Invoke(true);
                    return;
                }

                var request = BuildSettleRequest();
                if (request == null)
                    return;

                IsProcessing = true;
                Result = await _guideRepository.SettleAsync(request);
                RequestClose?.Invoke(true);
            }
            catch (Exception ex)
            {
                DialogErrorMessage = ex.Message;
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private GuideCommissionSettleRequestDto BuildSettleRequest()
        {
            var amount = Math.Round(Amount, 2);
            if (amount <= 0m)
            {
                DialogErrorMessage = "Amount must be greater than zero.";
                return null;
            }

            if (amount > RemainingAmount)
            {
                DialogErrorMessage = $"Amount cannot exceed the remaining commission of {RemainingAmount:N2}.";
                return null;
            }

            if (NeedsCashDrawerShift && !_userSession.CurrentShiftId.HasValue)
            {
                DialogErrorMessage = "No open shift was found for the current session. Open a shift before paying from the cash drawer.";
                return null;
            }

            var request = new GuideCommissionSettleRequestDto
            {
                GuideCommissionId = _row.Id,
                Amount = amount,
                PaidBy = _userSession.UserId,
                BranchId = _userSession.BranchId,
                ShiftId = _userSession.CurrentShiftId,
                Note = Note
            };

            switch (Mode)
            {
                case GuideCommissionActionMode.PayCash:
                    request.SettlementType = GuideSettlementTypes.Cash;
                    break;

                case GuideCommissionActionMode.BankDeposit:
                    if (string.IsNullOrWhiteSpace(BankReference))
                    {
                        DialogErrorMessage = "Enter the bank reference.";
                        return null;
                    }

                    request.SettlementType = GuideSettlementTypes.Bank;
                    request.BankReference = BankReference.Trim();
                    request.FromCashDrawer = FromCashDrawer;
                    break;

                default:
                    if (OffsetSale == null)
                    {
                        DialogErrorMessage = "Find the tea / item sale to offset first.";
                        return null;
                    }

                    if (amount > OffsetSale.AvailableAmount)
                    {
                        DialogErrorMessage = $"Offset amount cannot exceed the sale's available value of {OffsetSale.AvailableAmount:N2}.";
                        return null;
                    }

                    request.SettlementType = GuideSettlementTypes.ItemOffset;
                    request.OffsetSalesId = OffsetSale.SalesId;
                    break;
            }

            return request;
        }
    }
}
