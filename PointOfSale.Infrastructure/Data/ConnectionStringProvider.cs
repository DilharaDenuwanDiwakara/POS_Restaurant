using System;
using System.Configuration;
using System.Data.SqlClient;
using PointOfSale.Core.Exception;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.Infrastructure
{
    public sealed class ConnectionStringProvider : IConnectionStringProvider
    {
        private readonly IActiveDatabaseContext _activeDatabaseContext;
        private readonly DpapiConnectionProfileStore _profileStore;

        public ConnectionStringProvider(
            IActiveDatabaseContext activeDatabaseContext,
            DpapiConnectionProfileStore profileStore)
        {
            _activeDatabaseContext = activeDatabaseContext ?? throw new ArgumentNullException(nameof(activeDatabaseContext));
            _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        }

        public bool IsConfigured(string profileKey)
        {
            try
            {
                GetConnectionString(profileKey);
                return true;
            }
            catch (DatabaseProfileUnavailableException)
            {
                return false;
            }
        }

        public string GetConnectionString()
        {
            return GetConnectionString(_activeDatabaseContext.ActiveProfileKey);
        }

        public string GetConnectionString(string profileKey)
        {
            string connectionString;
            try
            {
                connectionString = _profileStore.Read(profileKey) ?? GetSafeFallback(profileKey);
            }
            catch (InvalidOperationException ex)
            {
                throw new DatabaseProfileUnavailableException(
                    profileKey,
                    DatabaseProfileFailureReason.Unreadable,
                    $"Database profile '{profileKey}' cannot be read for this Windows user.",
                    ex);
            }

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new DatabaseProfileUnavailableException(
                    profileKey,
                    DatabaseProfileFailureReason.Missing,
                    $"Database profile '{profileKey}' is not configured for this Windows user.");
            }

            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString);
                if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
                    throw new ArgumentException("Data Source and Initial Catalog are required.");
            }
            catch (Exception ex)
            {
                throw new DatabaseProfileUnavailableException(
                    profileKey,
                    DatabaseProfileFailureReason.Invalid,
                    $"Database profile '{profileKey}' is invalid.",
                    ex);
            }

            return connectionString;
        }

        private static string GetSafeFallback(string profileKey)
        {
            var setting = ConfigurationManager.ConnectionStrings[profileKey + "Fallback"];
            if (setting == null || string.IsNullOrWhiteSpace(setting.ConnectionString))
                return null;

            var builder = new SqlConnectionStringBuilder(setting.ConnectionString);
            if (!builder.IntegratedSecurity ||
                !string.IsNullOrWhiteSpace(builder.UserID) ||
                !string.IsNullOrWhiteSpace(builder.Password))
            {
                throw new InvalidOperationException(
                    $"Connection string '{profileKey}Fallback' must use Windows authentication and must not contain credentials.");
            }

            return setting.ConnectionString;
        }
    }
}
