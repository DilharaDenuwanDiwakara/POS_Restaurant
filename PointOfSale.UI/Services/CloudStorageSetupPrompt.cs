using System;
using System.Threading.Tasks;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Services;
using PointOfSale.UI.ViewModels.Settings;

namespace PointOfSale.UI.Services
{
    public interface ICloudStorageSetupPrompt
    {
        /// <summary>Shows the cloud storage configuration dialog. Returns true when credentials were saved.</summary>
        bool Prompt(string reason = null);

        /// <summary>
        /// Runs a cloud storage operation. If credentials are missing or unreadable, shows the setup
        /// dialog and retries once after a successful save; otherwise rethrows the original exception.
        /// </summary>
        Task<T> ExecuteAsync<T>(Func<Task<T>> operation);
    }

    public sealed class CloudStorageSetupPrompt : ICloudStorageSetupPrompt
    {
        public const string AdminPermission = "SETTINGS_CONFIG_CLOUD_STORAGE";

        private readonly IDialogService _dialogService;
        private readonly IUserSessionService _userSessionService;

        public CloudStorageSetupPrompt(IDialogService dialogService, IUserSessionService userSessionService)
        {
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        }

        public bool Prompt(string reason = null)
        {
            // HasPermission already grants Role ID 1 (administrator) full access.
            if (_userSessionService.CurrentUser != null && !_userSessionService.HasPermission(AdminPermission))
            {
                _dialogService.ShowMessage(
                    "Cloud storage is not configured on this computer. Ask an administrator to enter the Cloudflare R2 credentials.",
                    "Cloud Storage",
                    DialogMessageType.Warning);
                return false;
            }

            var result = _dialogService.ShowDialog<CloudStorageSetupViewModel>(vm => vm.Initialize(reason), out _);
            return result == true;
        }

        public async Task<T> ExecuteAsync<T>(Func<Task<T>> operation)
        {
            try
            {
                return await operation();
            }
            catch (CloudStorageNotConfiguredException ex)
            {
                if (!Prompt(ex.Message))
                    throw;
            }

            return await operation();
        }
    }
}
