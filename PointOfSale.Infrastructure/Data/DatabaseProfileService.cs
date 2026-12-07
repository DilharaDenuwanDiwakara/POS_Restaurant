using System;
using System.Collections.Generic;
using System.Linq;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.System;
using PointOfSale.Core.Services;

namespace PointOfSale.Infrastructure
{
    public sealed class DatabaseProfileService : IDatabaseProfileService
    {
        public const string SwitchProfilePermission = "SETTINGS_SWITCH_PROFILE";

        private static readonly IReadOnlyList<DatabaseProfile> AvailableProfiles =
            new List<DatabaseProfile>
            {
                new DatabaseProfile("Restaurant", "Restaurant"),
                new DatabaseProfile("TeaCenter", "Tea Center")
            }.AsReadOnly();

        private readonly IActiveDatabaseContext _activeDatabaseContext;
        private readonly IConnectionStringProvider _connectionStringProvider;
        private readonly IUserSessionService _userSessionService;

        public DatabaseProfileService(
            IActiveDatabaseContext activeDatabaseContext,
            IConnectionStringProvider connectionStringProvider,
            IUserSessionService userSessionService)
        {
            _activeDatabaseContext = activeDatabaseContext ?? throw new ArgumentNullException(nameof(activeDatabaseContext));
            _connectionStringProvider = connectionStringProvider ?? throw new ArgumentNullException(nameof(connectionStringProvider));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        }

        public IReadOnlyList<DatabaseProfile> Profiles => AvailableProfiles;

        public bool IsConfigured(string profileKey)
        {
            return _connectionStringProvider.IsConfigured(profileKey);
        }

        public void SelectProfile(string profileKey)
        {
            var profile = AvailableProfiles.FirstOrDefault(
                item => string.Equals(item.Key, profileKey, StringComparison.OrdinalIgnoreCase));
            if (profile == null)
                throw new InvalidOperationException($"Unknown database profile '{profileKey}'.");

            if (_userSessionService.CurrentUser != null)
            {
                if (!_userSessionService.HasPermission(SwitchProfilePermission))
                    throw new UnauthorizedAccessException("You do not have permission to switch database profiles.");

                if (_userSessionService.CurrentShiftId.HasValue)
                    throw new InvalidOperationException("Close the active shift before changing database profiles.");

                throw new InvalidOperationException(
                    "Database profiles can only be changed on the login screen. Sign out first so open work and windows can close safely.");
            }

            // Validate both DPAPI decryption and the required SQL fields before switching.
            _connectionStringProvider.GetConnectionString(profile.Key);

            _activeDatabaseContext.SwitchTo(profile);
        }
    }
}
