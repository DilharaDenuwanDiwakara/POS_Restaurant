using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.Infrastructure
{
    /// <summary>
    /// Stores Cloudflare R2 credentials encrypted with DPAPI (current Windows user) in
    /// %LocalAppData%\Nexora\Storage\r2_config.dat, using the same conventions as DpapiConnectionProfileStore.
    /// </summary>
    public sealed class DpapiR2CredentialStore : IR2CredentialStore
    {
        private const string FormatHeader = "NEXORA-R2-V1";
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Nexora.PointOfSale.CloudStorage.R2.v1");
        private readonly string _folder;

        public DpapiR2CredentialStore()
        {
            _folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Nexora",
                "Storage");
        }

        private string FilePath => Path.Combine(_folder, "r2_config.dat");

        public bool Exists()
        {
            return File.Exists(FilePath);
        }

        public R2StorageSettings Read()
        {
            var path = FilePath;
            if (!File.Exists(path))
                return null;

            byte[] protectedBytes = null;
            byte[] clearBytes = null;
            try
            {
                protectedBytes = File.ReadAllBytes(path);
                clearBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                return Deserialize(Encoding.UTF8.GetString(clearBytes));
            }
            catch (CryptographicException ex)
            {
                throw new InvalidOperationException(
                    "The saved cloud storage configuration cannot be decrypted for the current Windows user.", ex);
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException("The saved cloud storage configuration is corrupt.", ex);
            }
            finally
            {
                if (protectedBytes != null) Array.Clear(protectedBytes, 0, protectedBytes.Length);
                if (clearBytes != null) Array.Clear(clearBytes, 0, clearBytes.Length);
            }
        }

        public void Write(R2StorageSettings settings)
        {
            if (settings == null || string.IsNullOrWhiteSpace(settings.AccessKeyId) || string.IsNullOrWhiteSpace(settings.SecretAccessKey))
                throw new ArgumentException("An access key ID and secret access key are required.", nameof(settings));

            Directory.CreateDirectory(_folder);
            var path = FilePath;
            var tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
            byte[] clearBytes = null;
            byte[] protectedBytes = null;
            try
            {
                clearBytes = Encoding.UTF8.GetBytes(Serialize(settings));
                protectedBytes = ProtectedData.Protect(clearBytes, Entropy, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(tempPath, protectedBytes);

                if (File.Exists(path))
                    File.Replace(tempPath, path, null);
                else
                    File.Move(tempPath, path);
            }
            finally
            {
                if (clearBytes != null) Array.Clear(clearBytes, 0, clearBytes.Length);
                if (protectedBytes != null) Array.Clear(protectedBytes, 0, protectedBytes.Length);
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        // Each value is base64 encoded on its own line so any character is safe.
        private static string Serialize(R2StorageSettings s)
        {
            return string.Join("\n", new[]
            {
                FormatHeader,
                Encode(s.AccessKeyId),
                Encode(s.SecretAccessKey),
                Encode(s.ServiceUrl),
                Encode(s.BucketName)
            });
        }

        private static R2StorageSettings Deserialize(string text)
        {
            var lines = text.Split('\n');
            if (lines.Length < 5 || lines[0] != FormatHeader)
                throw new FormatException("Unrecognised R2 configuration format.");

            return new R2StorageSettings
            {
                AccessKeyId = Decode(lines[1]),
                SecretAccessKey = Decode(lines[2]),
                ServiceUrl = Decode(lines[3]),
                BucketName = Decode(lines[4])
            };
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        private static string Decode(string value)
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(value));
            return text.Length == 0 ? null : text;
        }
    }
}
