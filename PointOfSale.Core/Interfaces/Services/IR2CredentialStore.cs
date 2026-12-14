namespace PointOfSale.Core.Interfaces.Services
{
    /// <summary>Cloudflare R2 connection values kept in the per-user DPAPI store. Keep instances short-lived.</summary>
    public sealed class R2StorageSettings
    {
        public string AccessKeyId { get; set; }
        public string SecretAccessKey { get; set; }

        /// <summary>Optional override of the App.config service URL.</summary>
        public string ServiceUrl { get; set; }

        /// <summary>Optional override of the App.config bucket name.</summary>
        public string BucketName { get; set; }
    }

    public interface IR2CredentialStore
    {
        bool Exists();

        /// <summary>Returns the stored settings, or null when none are saved. Throws InvalidOperationException if they cannot be decrypted.</summary>
        R2StorageSettings Read();

        void Write(R2StorageSettings settings);
    }
}
