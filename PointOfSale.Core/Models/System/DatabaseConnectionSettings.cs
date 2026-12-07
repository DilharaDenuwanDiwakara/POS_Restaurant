using System;
using System.Security;

namespace PointOfSale.Core.Models.System
{
    public sealed class DatabaseConnectionSettings : IDisposable
    {
        public string ProfileKey { get; set; }
        public string ServerName { get; set; }
        public string DatabaseName { get; set; }
        public bool UseWindowsAuthentication { get; set; } = true;
        public string UserName { get; set; }
        public SecureString Password { get; set; }
        public bool TrustServerCertificate { get; set; } = true;

        public void Dispose()
        {
            Password?.Dispose();
            Password = null;
        }
    }
}
