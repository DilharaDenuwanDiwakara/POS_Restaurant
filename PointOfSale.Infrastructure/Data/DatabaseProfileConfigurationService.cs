using System;
using System.Data.SqlClient;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.System;
using PointOfSale.Core.Services;

namespace PointOfSale.Infrastructure
{
    public sealed class DatabaseProfileConfigurationService : IDatabaseProfileConfigurationService
    {
        private readonly DpapiConnectionProfileStore _profileStore;
        private readonly IActiveDatabaseContext _activeDatabaseContext;
        private readonly IDatabaseProfileService _databaseProfileService;
        private readonly IUserSessionService _userSessionService;

        public DatabaseProfileConfigurationService(
            DpapiConnectionProfileStore profileStore,
            IActiveDatabaseContext activeDatabaseContext,
            IDatabaseProfileService databaseProfileService,
            IUserSessionService userSessionService)
        {
            _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
            _activeDatabaseContext = activeDatabaseContext ?? throw new ArgumentNullException(nameof(activeDatabaseContext));
            _databaseProfileService = databaseProfileService ?? throw new ArgumentNullException(nameof(databaseProfileService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        }

        public async Task TestConnectionAsync(DatabaseConnectionSettings settings)
        {
            var connectionString = BuildConnectionString(settings);
            try
            {
                using (var connection = new SqlConnection(connectionString))
                    await connection.OpenAsync().ConfigureAwait(false);
            }
            finally
            {
                connectionString = null;
            }
        }

        public async Task SaveAndActivateAsync(DatabaseConnectionSettings settings)
        {
            // With no signed-in user (first run / recovery) the SQL credentials themselves are the gate.
            // Inside an active session the user must hold the admin permission.
            if (_userSessionService.CurrentUser != null &&
                !_userSessionService.HasPermission(DatabaseProfileService.SwitchProfilePermission))
                throw new UnauthorizedAccessException("You do not have permission to change database connections.");

            var connectionString = BuildConnectionString(settings);
            try
            {
                using (var connection = new SqlConnection(connectionString))
                    await connection.OpenAsync().ConfigureAwait(false);

                _profileStore.Write(settings.ProfileKey, connectionString);
                var profile = _databaseProfileService.Profiles.First(
                    item => string.Equals(item.Key, settings.ProfileKey, StringComparison.OrdinalIgnoreCase));
                _activeDatabaseContext.SwitchTo(profile);
            }
            finally
            {
                connectionString = null;
            }
        }

        private static string BuildConnectionString(DatabaseConnectionSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (string.IsNullOrWhiteSpace(settings.ProfileKey)) throw new ArgumentException("Profile is required.");
            if (string.IsNullOrWhiteSpace(settings.ServerName)) throw new ArgumentException("Server / instance is required.");
            if (string.IsNullOrWhiteSpace(settings.DatabaseName)) throw new ArgumentException("Database name is required.");

            var builder = new SqlConnectionStringBuilder
            {
                DataSource = settings.ServerName.Trim(),
                InitialCatalog = settings.DatabaseName.Trim(),
                IntegratedSecurity = settings.UseWindowsAuthentication,
                TrustServerCertificate = settings.TrustServerCertificate,
                ConnectTimeout = 5,
                ApplicationName = "Nexora Point of Sale"
            };

            if (!settings.UseWindowsAuthentication)
            {
                if (string.IsNullOrWhiteSpace(settings.UserName))
                    throw new ArgumentException("Username is required for SQL Server Authentication.");
                if (settings.Password == null || settings.Password.Length == 0)
                    throw new ArgumentException("Password is required for SQL Server Authentication.");

                builder.UserID = settings.UserName.Trim();
                var passwordPointer = IntPtr.Zero;
                string password = null;
                try
                {
                    passwordPointer = Marshal.SecureStringToBSTR(settings.Password);
                    password = Marshal.PtrToStringBSTR(passwordPointer);
                    builder.Password = password;
                }
                finally
                {
                    password = null;
                    if (passwordPointer != IntPtr.Zero) Marshal.ZeroFreeBSTR(passwordPointer);
                }
            }

            return builder.ConnectionString;
        }
    }
}
