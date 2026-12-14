using System;
using System.Configuration;

namespace PointOfSale.UI.Services
{
    /// <summary>Raised when R2 credentials are missing or cannot be decrypted; callers may prompt for setup and retry.</summary>
    public sealed class CloudStorageNotConfiguredException : ConfigurationErrorsException
    {
        public CloudStorageNotConfiguredException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }
}
