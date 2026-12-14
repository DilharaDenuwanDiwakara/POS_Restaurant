using System;
using System.Windows.Input;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Services;

namespace PointOfSale.UI.ViewModels.Settings
{
    /// <summary>Settings tab that lets an administrator update or rotate the R2 credentials.</summary>
    public class CloudStorageSettingsViewModel : BaseViewModel
    {
        private readonly ICloudStorageSetupPrompt _setupPrompt;
        private readonly IR2CredentialStore _credentialStore;

        public CloudStorageSettingsViewModel(ICloudStorageSetupPrompt setupPrompt, IR2CredentialStore credentialStore)
        {
            _setupPrompt = setupPrompt ?? throw new ArgumentNullException(nameof(setupPrompt));
            _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));

            ConfigureCommand = new RelayCommand(_ =>
            {
                if (_setupPrompt.Prompt())
                    RefreshStatus();
            });
            RefreshStatus();
        }

        public ICommand ConfigureCommand { get; }

        private string _statusText;
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        private void RefreshStatus()
        {
            StatusText = _credentialStore.Exists()
                ? "Credentials are saved for this Windows user. Use the button below to update or rotate them."
                : "No credentials are saved on this computer yet.";
        }
    }
}
