using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Security.Authentication;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using PointOfSale.Core.DTOs;
using PointOfSale.Core.Exception;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.Security;
using PointOfSale.Core.Models.System;
using PointOfSale.Core.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Services;
using PointOfSale.UI.ViewModels.Sales;
using PointOfSale.UI.ViewModels.Shell;
using PointOfSale.UI.Views.Sales;
using PointOfSale.UI.Views.Security;
using PointOfSale.UI.Views.Shell;

namespace PointOfSale.UI.ViewModels.Security
{
    public class LoginViewModel : BaseViewModel
    {
        private readonly IAuthService _authService;
        private readonly IUserSessionService _userSessionService;
        private readonly IServiceProvider _serviceProvider;
        private readonly IShiftRepository _shiftRepository;
        private readonly IDialogService _dialogService;
        private readonly IDatabaseProfileService _databaseProfileService;
        private readonly IActiveDatabaseContext _activeDatabaseContext;
        private readonly IDatabaseSetupPrompt _databaseSetupPrompt;

        public LoginViewModel(
            IAuthService authService,
            IUserSessionService userSessionService,
            IServiceProvider serviceProvider,
            IShiftRepository shiftRepository,
            IDialogService dialogService,
            IDatabaseProfileService databaseProfileService,
            IActiveDatabaseContext activeDatabaseContext,
            IDatabaseSetupPrompt databaseSetupPrompt)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            _shiftRepository = shiftRepository ?? throw new ArgumentNullException(nameof(shiftRepository));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _databaseProfileService = databaseProfileService ?? throw new ArgumentNullException(nameof(databaseProfileService));
            _activeDatabaseContext = activeDatabaseContext ?? throw new ArgumentNullException(nameof(activeDatabaseContext));

            _databaseSetupPrompt = databaseSetupPrompt ?? throw new ArgumentNullException(nameof(databaseSetupPrompt));

            Profiles = _databaseProfileService.Profiles;
            SelectedProfile = Profiles.FirstOrDefault(
                profile => string.Equals(profile.Key, _activeDatabaseContext.ActiveProfileKey, StringComparison.OrdinalIgnoreCase))
                ?? Profiles.FirstOrDefault();

            // Initialize commands
            ConfigureConnectionCommand = new RelayCommand(_ => ConfigureConnection());
            RevealConfigureConnectionCommand = new RelayCommand(_ =>
            {
                _connectionSetupRevealed = !_connectionSetupRevealed;
                OnPropertyChanged(nameof(ShowConfigureConnection));
            });
            LoginCommand = new AsyncRelayCommand(async _ => await HandleLoginAsync(), _ => CanExecute);

        }

        #region Properties
        public IReadOnlyList<DatabaseProfile> Profiles { get; }

        private DatabaseProfile _selectedProfile;
        public DatabaseProfile SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (SetProperty(ref _selectedProfile, value))
                {
                    OnPropertyChanged(nameof(SelectedProfileName));
                    OnPropertyChanged(nameof(ConfigureConnectionText));
                    OnPropertyChanged(nameof(ShowConfigureConnection));
                    RaiseCanExecuteChanged();
                }
            }
        }

        public string ConfigureConnectionText => SelectedProfile != null &&
            _databaseProfileService.IsConfigured(SelectedProfile.Key)
            ? $"Change {SelectedProfile.DisplayName} connection"
            : $"Set up {SelectedProfile?.DisplayName} connection";

        // The link is only needed for first-time setup. Once the selected profile is configured it is
        // hidden from ordinary users; Ctrl+Shift+F12 on the login window reveals it for administrators.
        private bool _connectionSetupRevealed;
        public bool ShowConfigureConnection => _connectionSetupRevealed ||
            SelectedProfile == null ||
            !_databaseProfileService.IsConfigured(SelectedProfile.Key);

        public string SelectedProfileName => SelectedProfile?.DisplayName ?? "Database";
        public bool CanSelectProfile => _userSessionService.CurrentUser == null ||
            _userSessionService.HasPermission("SETTINGS_SWITCH_PROFILE");

        private string _username;
        public string Username
        {
            get => _username;
            set
            {
                if (SetProperty(ref _username, value))
                {
                    ValidateUsername();
                    RaiseCanExecuteChanged();
                }

            }
        }

        private string _password;
        public string Password
        {
            get => _password;
            set
            {
                if (SetProperty(ref _password, value))
                {
                    ValidatePassword();
                    RaiseCanExecuteChanged();
                }

            }
        }

        // Validation gate for save button
        public bool CanExecute => !HasErrors &&
            SelectedProfile != null &&
            !string.IsNullOrWhiteSpace(Username) &&
            !string.IsNullOrWhiteSpace(Password);
        #endregion

        #region Commands
        public ICommand LoginCommand { get; }
        public ICommand ConfigureConnectionCommand { get; }
        public ICommand RevealConfigureConnectionCommand { get; }
        #endregion

        #region Methods
        // Lets one machine configure every profile (Restaurant, Tea Center, ...) independently.
        private void ConfigureConnection()
        {
            if (SelectedProfile == null) return;
            ErrorMessage = null;
            var targetKey = SelectedProfile.Key;
            if (_databaseSetupPrompt.Prompt(targetKey))
            {
                // The dialog may have saved a different profile than the one selected here.
                SelectedProfile = Profiles.FirstOrDefault(p => string.Equals(
                    p.Key, _activeDatabaseContext.ActiveProfileKey, StringComparison.OrdinalIgnoreCase)) ?? SelectedProfile;
            }
            _connectionSetupRevealed = false;
            OnPropertyChanged(nameof(ConfigureConnectionText));
            OnPropertyChanged(nameof(ShowConfigureConnection));
        }

        private async Task HandleLoginAsync()
        {
            await HandleLoginAsync(true);
        }

        private async Task HandleLoginAsync(bool allowProfileSetup)
        {
            ErrorMessage = null;
            ValidateAll();
            if (HasErrors) return;

            try
            {
                _databaseProfileService.SelectProfile(SelectedProfile.Key);
                var loginGeneration = _activeDatabaseContext.SwitchGeneration;
                var user = await _authService.LoginAsync(Username, Password);

                if (loginGeneration != _activeDatabaseContext.SwitchGeneration)
                {
                    _userSessionService.ClearSession();
                    throw new InvalidOperationException("The database profile changed during login. Please sign in again.");
                }

                _userSessionService.SetCurrentUser(user);

                await ContinueAuthenticatedLoginAsync(user, true);
            }
            catch (DatabaseProfileUnavailableException ex)
            {
                // Missing / undecryptable profile (new machine or different Windows user): offer setup.
                if (allowProfileSetup && _databaseSetupPrompt.Prompt(ex.ProfileKey, ex.Message))
                {
                    await HandleLoginAsync(false);
                    return;
                }

                ErrorMessage = ex.Message;
            }
            catch (AuthenticationException ex)
            {
                ErrorMessage = ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                ErrorMessage = ex.Message;
            }
            catch (InvalidOperationException ex)
            {
                ErrorMessage = ex.Message;
            }
            catch (Exception ex)
            {
                ErrorMessage = "Unexpected error occurred.";
                MessageBox.Show($"Login Failed: {ex.Message}", "Error");
            }
        }

        private async Task ContinueAuthenticatedLoginAsync(User user, bool allowDeviceRegistration)
        {
            var machineName = Environment.MachineName;
            var hasPosAccess = _userSessionService.HasPermission("ACCESS_POS_TERMINAL");
            var canAccessDashboard = _userSessionService.HasPermission("ACCESS_ADMIN_PANEL");
            TillShiftStatusDto activeTillShift = null;

            try
            {
                activeTillShift = await _shiftRepository.CheckActiveShiftAsync(
                    machineName,
                    user.UserId,
                    user.BranchId);
            }
            catch (SqlException ex) when (RequiresTerminalRegistration(ex))
            {
                if (!canAccessDashboard)
                {
                    _userSessionService.ClearSession();
                    ErrorMessage = "This terminal is unregistered. Please ask a Manager to log in to authorize it.";
                    MessageBox.Show(ErrorMessage, "Unregistered Terminal", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!allowDeviceRegistration)
                {
                    _userSessionService.ClearSession();
                    ErrorMessage = "This terminal is still unregistered. Please verify the terminal registration and try again.";
                    MessageBox.Show(ErrorMessage, "Unregistered Terminal", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var registrationResult = _dialogService.ShowDialog<DeviceRegistrationViewModel>(
                    vm => vm.Initialize(machineName, user.BranchId),
                    out var deviceRegistrationViewModel);

                if (registrationResult == true)
                {
                    await ContinueAuthenticatedLoginAsync(user, false);
                    return;
                }

                if (registrationResult == false && deviceRegistrationViewModel?.WasSkipped == true)
                {
                    if (canAccessDashboard)
                    {
                        OpenAdminDashboard();
                        return;
                    }

                    if (hasPosAccess)
                    {
                        if (!ResolveCashierShift(activeTillShift, machineName))
                        {
                            return;
                        }

                        OpenCashierSales();
                        return;
                    }

                    _userSessionService.ClearSession();
                    ErrorMessage = "No modules assigned to this account. Please contact your administrator.";
                    MessageBox.Show(ErrorMessage, "Access Denied", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _userSessionService.ClearSession();
                return;
            }

            if (canAccessDashboard)
            {
                OpenAdminDashboard();
                return;
            }

            if (hasPosAccess)
            {
                if (!ResolveCashierShift(activeTillShift, machineName))
                {
                    return;
                }

                OpenCashierSales();
                return;
            }

            _userSessionService.ClearSession();
            ErrorMessage = "No modules assigned to this account. Please contact your administrator.";
            MessageBox.Show(ErrorMessage, "Access Denied", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private bool ResolveCashierShift(TillShiftStatusDto activeTillShift, string machineName)
        {
            if (activeTillShift == null)
            {
                throw new InvalidOperationException($"Unable to resolve POS register for terminal '{machineName}'.");
            }

            if (activeTillShift.RequiresFloat)
            {
                var shiftDialogResult = _dialogService.ShowDialog<OpenShiftDialogViewModel>(
                    vm => vm.InitializeTerminal(activeTillShift.TillId, activeTillShift.RegisterName),
                    out var openShiftDialogViewModel);

                if (shiftDialogResult != true || openShiftDialogViewModel?.OpenedShift == null)
                {
                    _userSessionService.ClearSession();
                    return false;
                }

                _userSessionService.SetCurrentShift(openShiftDialogViewModel.OpenedShift.Id);
                return true;
            }

            if (!activeTillShift.ShiftId.HasValue)
            {
                throw new InvalidOperationException("The terminal shift state is invalid.");
            }

            _userSessionService.SetCurrentShift(activeTillShift.ShiftId.Value);
            return true;
        }

        private void OpenCashierSales()
        {
            var nextWindow = _serviceProvider.GetRequiredService<SalesView>();
            nextWindow.DataContext = _serviceProvider.GetRequiredService<SalesViewModel>();
            ShowNextWindow(nextWindow);
        }

        private void OpenAdminDashboard()
        {
            var nextWindow = _serviceProvider.GetRequiredService<MainView>();
            nextWindow.DataContext = _serviceProvider.GetRequiredService<MainViewModel>();
            ShowNextWindow(nextWindow);
        }

        private void ShowNextWindow(Window nextWindow)
        {
            Application.Current.MainWindow = nextWindow;
            nextWindow.Show();

            Application.Current.Windows.OfType<LoginView>().FirstOrDefault()?.Close();
        }

        private static bool RequiresTerminalRegistration(SqlException ex)
        {
            return ex.Number == 51012 ||
                   ex.Number == 51013 ||
                   ex.Message.IndexOf("Unregistered Terminal", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        #endregion

        #region FormHelpers
        private void RaiseCanExecuteChanged()
        {
            (LoginCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
        #endregion

        #region Validation
        private void ValidateAll()
        {
            ValidateUsername();
            ValidatePassword();
        }
        private void ValidateUsername()
        {
            ClearErrors(nameof(Username));
            if (string.IsNullOrWhiteSpace(Username))
                AddError(nameof(Username), "Username is required.");
            else if (!Regex.IsMatch(Username, @"^[a-zA-Z0-9]+$"))
                AddError(nameof(Username), "Username must be alphanumeric (no spaces).");
        }
        private void ValidatePassword()
        {
            ClearErrors(nameof(Password));
            if (string.IsNullOrWhiteSpace(Password))
                AddError(nameof(Password), "Password is required ");
        }
        #endregion
    }
}
