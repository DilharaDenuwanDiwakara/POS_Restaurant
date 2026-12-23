using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;

namespace PointOfSale.UI.ViewModels.Sales
{
    /// <summary>Sales -> Guide Commissions: settlement queue, payment actions and voucher reprint.</summary>
    public class GuideCommissionsViewModel : BaseViewModel
    {
        private readonly IGuideRepository _guideRepository;
        private readonly IUserSessionService _userSession;
        private readonly IDialogService _dialogService;
        private readonly ICashVoucherPrintService _printService;

        private DateTime _fromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private DateTime _toDate = DateTime.Today;
        private string _selectedStatus = GuideCommissionStatuses.All;
        private string _searchText;
        private GuideCommissionQueueRowDto _selectedRow;
        private GuideCommissionSettlementDto _selectedSettlement;
        private bool _isBusy;
        private decimal _totalCommission;
        private decimal _totalSettled;
        private decimal _totalRemaining;

        public GuideCommissionsViewModel(
            IGuideRepository guideRepository,
            IUserSessionService userSession,
            IDialogService dialogService,
            ICashVoucherPrintService printService)
        {
            _guideRepository = guideRepository ?? throw new ArgumentNullException(nameof(guideRepository));
            _userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _printService = printService ?? throw new ArgumentNullException(nameof(printService));

            SearchCommand = new AsyncRelayCommand(async _ => await LoadAsync(), _ => !IsBusy);
            LinkGuideCommand = new AsyncRelayCommand(async p => await RunActionAsync(p, GuideCommissionActionMode.LinkGuide),
                p => !IsBusy && Resolve(p)?.NeedsGuide == true);
            PayCashCommand = new AsyncRelayCommand(async p => await RunActionAsync(p, GuideCommissionActionMode.PayCash),
                p => !IsBusy && Resolve(p)?.IsSettleable == true);
            BankDepositCommand = new AsyncRelayCommand(async p => await RunActionAsync(p, GuideCommissionActionMode.BankDeposit),
                p => !IsBusy && Resolve(p)?.IsSettleable == true);
            ItemOffsetCommand = new AsyncRelayCommand(async p => await RunActionAsync(p, GuideCommissionActionMode.ItemOffset),
                p => !IsBusy && Resolve(p)?.IsSettleable == true);
            ReprintVoucherCommand = new AsyncRelayCommand(async p => await ReprintAsync(p),
                p => !IsBusy && (p is GuideCommissionSettlementDto || SelectedSettlement != null || SelectedRow?.HasSettlement == true));

            _ = LoadAsync();
        }

        public ObservableCollection<string> StatusOptions { get; } = new ObservableCollection<string>
        {
            GuideCommissionStatuses.All, GuideCommissionStatuses.Pending, GuideCommissionStatuses.Partial, GuideCommissionStatuses.Paid
        };

        public ObservableCollection<GuideCommissionQueueRowDto> Rows { get; } = new ObservableCollection<GuideCommissionQueueRowDto>();
        public ObservableCollection<GuideCommissionSettlementDto> Settlements { get; } = new ObservableCollection<GuideCommissionSettlementDto>();

        public ICommand SearchCommand { get; }
        public ICommand LinkGuideCommand { get; }
        public ICommand PayCashCommand { get; }
        public ICommand BankDepositCommand { get; }
        public ICommand ItemOffsetCommand { get; }
        public ICommand ReprintVoucherCommand { get; }

        public DateTime FromDate { get => _fromDate; set => SetProperty(ref _fromDate, value); }
        public DateTime ToDate { get => _toDate; set => SetProperty(ref _toDate, value); }
        public string SelectedStatus { get => _selectedStatus; set => SetProperty(ref _selectedStatus, value); }
        public string SearchText { get => _searchText; set => SetProperty(ref _searchText, value); }

        public GuideCommissionQueueRowDto SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (SetProperty(ref _selectedRow, value))
                {
                    SelectedSettlement = null;
                    OnPropertyChanged(nameof(HintMessage));
                    CommandManager.InvalidateRequerySuggested();
                    _ = LoadSettlementsAsync();
                }
            }
        }

        public GuideCommissionSettlementDto SelectedSettlement
        {
            get => _selectedSettlement;
            set
            {
                if (SetProperty(ref _selectedSettlement, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>Subtle hint explaining why an action is unavailable or what will be needed.</summary>
        public string HintMessage
        {
            get
            {
                var row = SelectedRow;
                if (row == null) return "Select a commission to see the available actions.";
                if (!row.IsSettleable) return "This commission is fully settled - no payment actions available.";

                var hints = new System.Collections.Generic.List<string>();
                if (row.NeedsGuide) hints.Add("No guide linked yet - you can pay now or link a guide first.");
                if (!_userSession.CurrentShiftId.HasValue) hints.Add("No open shift - cash payments cannot deduct from the cash float until a shift is open.");
                if (!row.HasSettlement) hints.Add("No voucher generated yet.");
                return string.Join("  ", hints);
            }
        }

        public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
        public decimal TotalCommission { get => _totalCommission; private set => SetProperty(ref _totalCommission, value); }
        public decimal TotalSettled { get => _totalSettled; private set => SetProperty(ref _totalSettled, value); }
        public decimal TotalRemaining { get => _totalRemaining; private set => SetProperty(ref _totalRemaining, value); }

        private GuideCommissionQueueRowDto Resolve(object parameter) => parameter as GuideCommissionQueueRowDto ?? SelectedRow;

        private async Task LoadAsync(long? reselectId = null)
        {
            try
            {
                IsBusy = true;
                ErrorMessage = null;

                if (_userSession.BranchId <= 0)
                {
                    ErrorMessage = "Current user branch is not assigned.";
                    return;
                }

                var rows = await _guideRepository.GetCommissionQueueAsync(new GuideCommissionFilterDto
                {
                    BranchId = _userSession.BranchId,
                    FromDate = FromDate,
                    ToDate = ToDate,
                    Status = SelectedStatus,
                    Search = SearchText
                });

                var keep = reselectId ?? SelectedRow?.Id;
                Rows.Clear();
                foreach (var row in rows)
                    Rows.Add(row);

                TotalCommission = rows.Sum(x => x.CommissionAmount);
                TotalSettled = rows.Sum(x => x.SettledAmount);
                TotalRemaining = rows.Sum(x => x.RemainingAmount);

                SelectedRow = keep.HasValue ? Rows.FirstOrDefault(x => x.Id == keep.Value) : null;
                OnPropertyChanged(nameof(HintMessage));
                CommandManager.InvalidateRequerySuggested();
            }
            catch (Exception ex)
            {
                Trace.TraceError("Guide commission load failed: " + ex);
                ErrorMessage = ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task LoadSettlementsAsync()
        {
            Settlements.Clear();
            var row = SelectedRow;
            if (row == null || !row.HasSettlement)
                return;

            try
            {
                var items = await _guideRepository.GetSettlementsAsync(row.Id);
                if (!ReferenceEquals(row, SelectedRow))
                    return; // selection moved on while loading

                Settlements.Clear();
                foreach (var item in items)
                    Settlements.Add(item);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
            }
        }

        private async Task RunActionAsync(object parameter, GuideCommissionActionMode mode)
        {
            var row = Resolve(parameter);
            if (row == null) return;

            GuideCommissionActionDialogViewModel dialog = null;
            var confirmed = _dialogService.ShowDialog<GuideCommissionActionDialogViewModel>(
                vm => { _ = vm.InitializeAsync(row, mode); }, out dialog);
            if (confirmed != true) return;

            await LoadAsync(row.Id);

            if (mode == GuideCommissionActionMode.LinkGuide || dialog?.Result == null) return;

            var result = dialog.Result;
            var message = $"Voucher {result.VoucherNumber} saved. Remaining commission: {result.RemainingAmount:N2} ({result.NewStatus}).";
            _dialogService.ShowMessage(message, "Guide Commission", DialogMessageType.Information);

            await PrintAsync(result.SettlementId);
        }

        private async Task ReprintAsync(object parameter)
        {
            var settlementId = parameter is GuideCommissionSettlementDto settlement
                ? settlement.Id
                : SelectedSettlement?.Id ?? SelectedRow?.LastSettlementId;
            if (!settlementId.HasValue) return;

            await PrintAsync(settlementId.Value);
        }

        // Same Crystal print path as Cash In-Out; runs off the UI thread because PrintToPrinter blocks while spooling.
        private async Task PrintAsync(long settlementId)
        {
            try
            {
                await Task.Run(() => _printService.PrintGuideCommissionVoucher(_guideRepository.GetVoucherReportData(settlementId)));
            }
            catch (Exception ex)
            {
                Trace.TraceError("Guide voucher print failed: " + ex);
                _dialogService.ShowMessage("Print Failed: " + ex.Message, "Print Error", DialogMessageType.Error);
            }
        }
    }
}
