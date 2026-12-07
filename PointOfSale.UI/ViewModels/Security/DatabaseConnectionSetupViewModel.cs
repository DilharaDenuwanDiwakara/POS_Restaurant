using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using System.Windows.Input;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.System;
using PointOfSale.UI.Commands;

namespace PointOfSale.UI.ViewModels.Security
{
    public class DatabaseConnectionSetupViewModel : BaseViewModel
    {
        private readonly IDatabaseProfileConfigurationService _configurationService;
        private readonly IDatabaseProfileService _profileService;
        private SecureString _password;
        private string _suggestedDatabaseName;

        public DatabaseConnectionSetupViewModel(
            IDatabaseProfileConfigurationService configurationService,
            IDatabaseProfileService profileService)
        {
            _configurationService = configurationService ?? throw new ArgumentNullException(nameof(configurationService));
            _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));

            Profiles = _profileService.Profiles;
            _serverName = "(local)";

            TestConnectionCommand = new AsyncRelayCommand(async _ => await TestAsync(), _ => CanSubmit);
            SaveCommand = new AsyncRelayCommand(async _ => await SaveAsync(), _ => CanSubmit);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
        }

        public event Action<bool> RequestClose;

        public IReadOnlyList<DatabaseProfile> Profiles { get; }

        public AsyncRelayCommand TestConnectionCommand { get; }
        public AsyncRelayCommand SaveCommand { get; }
        public ICommand CancelCommand { get; }

        private DatabaseProfile _selectedProfile;
        public DatabaseProfile SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (!SetProperty(ref _selectedProfile, value)) return;
                ApplySuggestedDatabaseName();
                RaiseCommandState();
            }
        }

        private string _serverName;
        public string ServerName
        {
            get => _serverName;
            set { if (SetProperty(ref _serverName, value)) RaiseCommandState(); }
        }

        private string _databaseName;
        public string DatabaseName
        {
            get => _databaseName;
            set { if (SetProperty(ref _databaseName, value)) RaiseCommandState(); }
        }

        private bool _useWindowsAuthentication = true;
        public bool UseWindowsAuthentication
        {
            get => _useWindowsAuthentication;
            set
            {
                if (!SetProperty(ref _useWindowsAuthentication, value)) return;
                OnPropertyChanged(nameof(UseSqlAuthentication));
                RaiseCommandState();
            }
        }

        public bool UseSqlAuthentication
        {
            get => !_useWindowsAuthentication;
            set => UseWindowsAuthentication = !value;
        }

        private string _userName;
        public string UserName
        {
            get => _userName;
            set { if (SetProperty(ref _userName, value)) RaiseCommandState(); }
        }

        private bool _trustServerCertificate = true;
        public bool TrustServerCertificate
        {
            get => _trustServerCertificate;
            set => SetProperty(ref _trustServerCertificate, value);
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                    RaiseCommandState();
            }
        }

        private string _statusMessage;
        public string StatusMessage
        {
            get => _statusMessage;
            private set
            {
                if (SetProperty(ref _statusMessage, value))
                    OnPropertyChanged(nameof(HasStatus));
            }
        }

        public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

        private string _introMessage;
        public string IntroMessage
        {
            get => _introMessage;
            private set => SetProperty(ref _introMessage, value);
        }

        private bool CanSubmit =>
            !IsBusy &&
            SelectedProfile != null &&
            !string.IsNullOrWhiteSpace(ServerName) &&
            !string.IsNullOrWhiteSpace(DatabaseName) &&
            (UseWindowsAuthentication || !string.IsNullOrWhiteSpace(UserName));

        public void Initialize(string profileKey, string reason)
        {
            SelectedProfile = Profiles.FirstOrDefault(
                p => string.Equals(p.Key, profileKey, StringComparison.OrdinalIgnoreCase)) ?? Profiles.FirstOrDefault();
            IntroMessage = string.IsNullOrWhiteSpace(reason)
                ? "Enter the SQL Server connection for this profile. It is encrypted for the current Windows user."
                : reason + " Enter the SQL Server connection to continue.";
        }

        /// <summary>Called by the view; takes ownership of a copy so the PasswordBox can be cleared freely.</summary>
        public void SetPassword(SecureString password)
        {
            _password?.Dispose();
            _password = password?.Copy();
            if (_password != null) _password.MakeReadOnly();
            RaiseCommandState();
        }

        private void ApplySuggestedDatabaseName()
        {
            // Only replace the name if the user hasn't typed their own.
            if (string.IsNullOrWhiteSpace(_databaseName) ||
                string.Equals(_databaseName, _suggestedDatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                _suggestedDatabaseName = _selectedProfile == null ? null : "POS_" + _selectedProfile.Key;
                DatabaseName = _suggestedDatabaseName;
            }
        }

        private async Task TestAsync()
        {
            if (!Validate()) return;
            await RunAsync(async settings =>
            {
                await _configurationService.TestConnectionAsync(settings);
                StatusMessage = "Connection successful.";
                ErrorMessage = null;
            });
        }

        private async Task SaveAsync()
        {
            if (!Validate()) return;
            var saved = false;
            await RunAsync(async settings =>
            {
                await _configurationService.SaveAndActivateAsync(settings);
                saved = true;
            });
            if (saved)
                RequestClose?.Invoke(true);
        }

        private bool Validate()
        {
            ErrorMessage = null;
            StatusMessage = null;
            if (UseSqlAuthentication && (_password == null || _password.Length == 0))
            {
                ErrorMessage = "Password is required for SQL Server Authentication.";
                return false;
            }
            return true;
        }

        private async Task RunAsync(Func<DatabaseConnectionSettings, Task> action)
        {
            IsBusy = true;
            // The service gets its own copy of the password and disposes it when done.
            using (var settings = BuildSettings())
            {
                try
                {
                    await action(settings);
                }
                catch (SqlException ex)
                {
                    StatusMessage = null;
                    ErrorMessage = "Connection failed: " + ex.Message;
                }
                catch (UnauthorizedAccessException ex)
                {
                    StatusMessage = null;
                    ErrorMessage = ex.Message;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.IO.IOException)
                {
                    StatusMessage = null;
                    ErrorMessage = ex.Message;
                }
                finally
                {
                    IsBusy = false;
                }
            }
        }

        private DatabaseConnectionSettings BuildSettings()
        {
            return new DatabaseConnectionSettings
            {
                ProfileKey = SelectedProfile?.Key,
                ServerName = ServerName,
                DatabaseName = DatabaseName,
                UseWindowsAuthentication = UseWindowsAuthentication,
                UserName = UseWindowsAuthentication ? null : UserName,
                Password = UseWindowsAuthentication ? null : _password?.Copy(),
                TrustServerCertificate = TrustServerCertificate
            };
        }

        private void RaiseCommandState()
        {
            TestConnectionCommand.RaiseCanExecuteChanged();
            SaveCommand.RaiseCanExecuteChanged();
        }
    }
}
