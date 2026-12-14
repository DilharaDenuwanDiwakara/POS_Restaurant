using System;
using System.Configuration;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Tasks;
using System.Windows.Input;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Services;

namespace PointOfSale.UI.ViewModels.Settings
{
    public class CloudStorageSetupViewModel : BaseViewModel
    {
        private readonly IR2CredentialStore _credentialStore;
        private readonly CloudStorageService _storageService;
        private SecureString _secret;

        public CloudStorageSetupViewModel(IR2CredentialStore credentialStore, CloudStorageService storageService)
        {
            _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
            _storageService = storageService ?? throw new ArgumentNullException(nameof(storageService));

            TestConnectionCommand = new AsyncRelayCommand(async _ => await TestAsync(), _ => CanSubmit);
            SaveCommand = new AsyncRelayCommand(async _ => await SaveAsync(), _ => CanSubmit);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
        }

        public event Action<bool> RequestClose;

        public AsyncRelayCommand TestConnectionCommand { get; }
        public AsyncRelayCommand SaveCommand { get; }
        public ICommand CancelCommand { get; }

        private string _accessKeyId;
        public string AccessKeyId
        {
            get => _accessKeyId;
            set { if (SetProperty(ref _accessKeyId, value)) RaiseCommandState(); }
        }

        private string _serviceUrl;
        public string ServiceUrl
        {
            get => _serviceUrl;
            set { if (SetProperty(ref _serviceUrl, value)) RaiseCommandState(); }
        }

        private string _bucketName;
        public string BucketName
        {
            get => _bucketName;
            set { if (SetProperty(ref _bucketName, value)) RaiseCommandState(); }
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set { if (SetProperty(ref _isBusy, value)) RaiseCommandState(); }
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
            !string.IsNullOrWhiteSpace(AccessKeyId) &&
            !string.IsNullOrWhiteSpace(ServiceUrl) &&
            !string.IsNullOrWhiteSpace(BucketName) &&
            _secret != null && _secret.Length > 0;

        public void Initialize(string reason)
        {
            R2StorageSettings existing = null;
            try
            {
                existing = _credentialStore.Read();
            }
            catch (InvalidOperationException)
            {
                // Unreadable on this Windows account: the user simply re-enters the values.
            }

            AccessKeyId = existing?.AccessKeyId;
            ServiceUrl = !string.IsNullOrWhiteSpace(existing?.ServiceUrl)
                ? existing.ServiceUrl
                : ConfigurationManager.AppSettings["CloudflareR2ServiceUrl"];
            BucketName = !string.IsNullOrWhiteSpace(existing?.BucketName)
                ? existing.BucketName
                : ConfigurationManager.AppSettings["CloudflareR2BucketName"];

            IntroMessage = string.IsNullOrWhiteSpace(reason)
                ? "Enter the Cloudflare R2 credentials. They are encrypted for the current Windows user and never stored in App.config."
                : reason + " The credentials are encrypted for the current Windows user.";
        }

        /// <summary>Called by the view; takes a copy so the PasswordBox can be cleared freely.</summary>
        public void SetSecret(SecureString secret)
        {
            _secret?.Dispose();
            _secret = secret?.Copy();
            _secret?.MakeReadOnly();
            RaiseCommandState();
        }

        public void ClearSecret()
        {
            _secret?.Dispose();
            _secret = null;
        }

        private async Task TestAsync()
        {
            await RunAsync(async settings =>
            {
                await _storageService.TestConnectionAsync(settings);
                StatusMessage = "Connection successful. The bucket is reachable with these credentials.";
            });
        }

        private async Task SaveAsync()
        {
            var saved = false;
            await RunAsync(settings =>
            {
                _credentialStore.Write(settings);
                saved = true;
                return Task.CompletedTask;
            });

            if (saved)
                RequestClose?.Invoke(true);
        }

        private async Task RunAsync(Func<R2StorageSettings, Task> action)
        {
            ErrorMessage = null;
            StatusMessage = null;
            IsBusy = true;
            try
            {
                await action(BuildSettings());
            }
            catch (Exception ex)
            {
                StatusMessage = null;
                ErrorMessage = "Cloud storage check failed: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private R2StorageSettings BuildSettings()
        {
            var bstr = IntPtr.Zero;
            try
            {
                bstr = Marshal.SecureStringToBSTR(_secret);
                return new R2StorageSettings
                {
                    AccessKeyId = AccessKeyId.Trim(),
                    SecretAccessKey = Marshal.PtrToStringBSTR(bstr),
                    ServiceUrl = ServiceUrl.Trim(),
                    BucketName = BucketName.Trim()
                };
            }
            finally
            {
                if (bstr != IntPtr.Zero) Marshal.ZeroFreeBSTR(bstr);
            }
        }

        private void RaiseCommandState()
        {
            TestConnectionCommand.RaiseCanExecuteChanged();
            SaveCommand.RaiseCanExecuteChanged();
        }
    }
}
