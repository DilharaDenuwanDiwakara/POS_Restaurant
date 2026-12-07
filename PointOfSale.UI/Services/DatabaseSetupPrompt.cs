using System;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Services;
using PointOfSale.UI.ViewModels.Security;

namespace PointOfSale.UI.Services
{
    public interface IDatabaseSetupPrompt
    {
        /// <summary>Returns true when the profile is usable, prompting for setup if it is not.</summary>
        bool EnsureConfigured(string profileKey);

        /// <summary>Shows the connection setup dialog. Returns true when a profile was saved and activated.</summary>
        bool Prompt(string profileKey, string reason = null);
    }

    public sealed class DatabaseSetupPrompt : IDatabaseSetupPrompt
    {
        private const string AdminPermission = "SETTINGS_SWITCH_PROFILE";

        private readonly IDatabaseProfileService _profileService;
        private readonly IDialogService _dialogService;
        private readonly IUserSessionService _userSessionService;

        public DatabaseSetupPrompt(
            IDatabaseProfileService profileService,
            IDialogService dialogService,
            IUserSessionService userSessionService)
        {
            _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        }

        public bool EnsureConfigured(string profileKey)
        {
            return _profileService.IsConfigured(profileKey) || Prompt(profileKey);
        }

        public bool Prompt(string profileKey, string reason = null)
        {
            // Inside an active session: require the admin permission AND a fresh manager PIN confirmation.
            // On the login screen / first run there is no session and no reachable database to check
            // against, so the SQL credentials entered in the dialog are the gate.
            if (_userSessionService.CurrentUser != null)
            {
                if (!_userSessionService.HasPermission(AdminPermission))
                {
                    _dialogService.ShowMessage(
                        "You do not have permission to change database connections.",
                        "Access Denied",
                        DialogMessageType.Warning);
                    return false;
                }

                var auth = _dialogService.ShowDialog<ManagerAuthorizationViewModel>(
                    vm =>
                    {
                        vm.RequiredPermission = AdminPermission;
                        vm.ActionDescription = "change the database connection";
                    },
                    out var authVm);
                if (auth != true || authVm == null || !authVm.IsAuthorized)
                    return false;
            }

            var result = _dialogService.ShowDialog<DatabaseConnectionSetupViewModel>(
                vm => vm.Initialize(profileKey, reason),
                out _);
            return result == true;
        }
    }
}
