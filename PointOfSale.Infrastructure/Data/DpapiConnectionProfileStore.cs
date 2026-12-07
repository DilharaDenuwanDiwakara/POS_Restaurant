using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PointOfSale.Infrastructure
{
    public sealed class DpapiConnectionProfileStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Nexora.PointOfSale.ConnectionProfiles.v1");
        private readonly string _profileFolder;

        public DpapiConnectionProfileStore()
        {
            _profileFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Nexora",
                "ConnectionProfiles");
        }

        public bool Exists(string profileKey)
        {
            return File.Exists(GetProfilePath(profileKey)) || File.Exists(GetLegacyProfilePath(profileKey));
        }

        public string Read(string profileKey)
        {
            var path = GetProfilePath(profileKey);
            if (!File.Exists(path))
                path = GetLegacyProfilePath(profileKey);
            if (!File.Exists(path))
                return null;

            byte[] protectedBytes = null;
            byte[] clearBytes = null;
            try
            {
                protectedBytes = File.ReadAllBytes(path);
                clearBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(clearBytes);
            }
            catch (CryptographicException ex)
            {
                throw new InvalidOperationException(
                    $"The '{profileKey}' database profile cannot be decrypted for the current Windows user.", ex);
            }
            finally
            {
                if (protectedBytes != null) Array.Clear(protectedBytes, 0, protectedBytes.Length);
                if (clearBytes != null) Array.Clear(clearBytes, 0, clearBytes.Length);
            }
        }

        public void Write(string profileKey, string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("A connection string is required.", nameof(connectionString));

            Directory.CreateDirectory(_profileFolder);
            var profilePath = GetProfilePath(profileKey);
            var tempPath = profilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            byte[] clearBytes = null;
            byte[] protectedBytes = null;
            try
            {
                clearBytes = Encoding.UTF8.GetBytes(connectionString);
                protectedBytes = ProtectedData.Protect(clearBytes, Entropy, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(tempPath, protectedBytes);

                if (File.Exists(profilePath))
                    File.Replace(tempPath, profilePath, null);
                else
                    File.Move(tempPath, profilePath);
            }
            finally
            {
                if (clearBytes != null) Array.Clear(clearBytes, 0, clearBytes.Length);
                if (protectedBytes != null) Array.Clear(protectedBytes, 0, protectedBytes.Length);
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        private string GetProfilePath(string profileKey)
        {
            ValidateProfileKey(profileKey);
            return Path.Combine(_profileFolder, profileKey + ".dat");
        }

        private string GetLegacyProfilePath(string profileKey)
        {
            ValidateProfileKey(profileKey);
            return Path.Combine(_profileFolder, profileKey + ".bin");
        }

        private static void ValidateProfileKey(string profileKey)
        {
            if (string.IsNullOrWhiteSpace(profileKey))
                throw new ArgumentException("A profile key is required.", nameof(profileKey));

            foreach (var character in profileKey)
            {
                if (!char.IsLetterOrDigit(character) && character != '-' && character != '_')
                    throw new ArgumentException("The profile key contains invalid characters.", nameof(profileKey));
            }

        }
    }
}
