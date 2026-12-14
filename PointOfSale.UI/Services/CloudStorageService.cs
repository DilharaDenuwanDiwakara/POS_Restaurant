using System;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using PointOfSale.Core.Common;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.UI.Services
{
    public sealed class CloudStorageService : IDisposable
    {
        private const string ServiceUrlSettingName = "CloudflareR2ServiceUrl";
        private const string BucketNameSettingName = "CloudflareR2BucketName";
        private const string PublicBaseUrlSettingName = "CloudflareR2PublicBaseUrl";
        private const string SignedUrlMinutesSettingName = "CloudflareR2SignedUrlMinutes";
        private const string PreviewFolderName = "Nexora\\Preview";

        private readonly IR2CredentialStore _credentialStore;

        public CloudStorageService(IR2CredentialStore credentialStore)
        {
            _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        }

        /// <summary>
        /// A short-lived S3 client built from freshly resolved credentials. Dispose it as soon as the
        /// operation finishes so the decrypted secret does not outlive the call.
        /// </summary>
        private sealed class ClientLease : IDisposable
        {
            public ClientLease(AmazonS3Client client, string bucketName)
            {
                Client = client;
                BucketName = bucketName;
            }

            public AmazonS3Client Client { get; }
            public string BucketName { get; }

            public void Dispose()
            {
                Client.Dispose();
            }
        }

        /// <summary>True when credentials resolve from the DPAPI store (or the environment fallback).</summary>
        public bool IsConfigured()
        {
            try
            {
                using (CreateLease())
                {
                    return true;
                }
            }
            catch (CloudStorageNotConfiguredException)
            {
                return false;
            }
        }

        public Task<string> UploadFileAsync(string localFilePath, string folderName)
        {
            return UploadFileAsync(localFilePath, folderName, null);
        }

        public async Task<string> UploadFileAsync(string localFilePath, string folderName, string fileName)
        {
            var safeFileName = ValidateUploadSource(localFilePath, fileName);
            var objectKey = BuildObjectKey(folderName, safeFileName);
            await PutObjectAsync(localFilePath, objectKey, safeFileName).ConfigureAwait(false);
            return objectKey;
        }

        /// <summary>Uploads a supplier document to suppliers/{supplierId}/{guid}_{sanitizedFileName} and returns the object key.</summary>
        public async Task<string> UploadSupplierDocumentAsync(int supplierId, string localFilePath, string fileName)
        {
            if (supplierId <= 0)
                throw new ArgumentOutOfRangeException(nameof(supplierId), "A saved supplier is required before uploading documents.");

            var safeFileName = ValidateUploadSource(localFilePath, fileName);
            var objectKey = $"suppliers/{supplierId}/{Guid.NewGuid():N}_{safeFileName}";
            await PutObjectAsync(localFilePath, objectKey, safeFileName).ConfigureAwait(false);
            return objectKey;
        }

        public async Task<string> UploadPublicFileAsync(string localFilePath, string folderName, string fileName)
        {
            var safeFileName = ValidateUploadSource(localFilePath, fileName);
            var objectKey = BuildObjectKey(folderName, safeFileName);
            await PutObjectAsync(localFilePath, objectKey, safeFileName).ConfigureAwait(false);
            return GetPublicFileUrl(objectKey);
        }

        /// <summary>Downloads an object to the given local path (overwriting it).</summary>
        public async Task DownloadFileAsync(string objectKey, string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(objectKey))
                throw new ArgumentException("An object key is required.", nameof(objectKey));
            if (string.IsNullOrWhiteSpace(destinationPath))
                throw new ArgumentException("A destination path is required.", nameof(destinationPath));

            using (var lease = CreateLease())
            {
                var request = new GetObjectRequest { BucketName = lease.BucketName, Key = NormalizeObjectKey(objectKey) };
                using (var response = await lease.Client.GetObjectAsync(request).ConfigureAwait(false))
                using (var target = File.Create(destinationPath))
                {
                    await response.ResponseStream.CopyToAsync(target).ConfigureAwait(false);
                }
            }
        }

        /// <summary>Downloads an object into a private temp preview folder and returns the local path.</summary>
        public async Task<string> DownloadToTempFileAsync(string objectKey, string displayFileName)
        {
            var folder = Path.Combine(Path.GetTempPath(), PreviewFolderName, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            var fileName = SanitizeFileName(string.IsNullOrWhiteSpace(displayFileName)
                ? Path.GetFileName(NormalizeObjectKey(objectKey))
                : displayFileName);
            var path = Path.Combine(folder, fileName);

            try
            {
                await DownloadFileAsync(objectKey, path).ConfigureAwait(false);
            }
            catch
            {
                DeleteTempPreview(path);
                throw;
            }

            return path;
        }

        /// <summary>Deletes a temp preview file and its unique parent folder. Never throws.</summary>
        public static void DeleteTempPreview(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                var folder = Path.GetDirectoryName(path);
                if (folder == null || !IsInsidePreviewRoot(folder)) return;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Removes preview folders left behind by earlier sessions. Never throws.</summary>
        public static void CleanupStalePreviews(TimeSpan olderThan)
        {
            try
            {
                var root = Path.Combine(Path.GetTempPath(), PreviewFolderName);
                if (!Directory.Exists(root)) return;

                foreach (var folder in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (DateTime.UtcNow - Directory.GetCreationTimeUtc(folder) > olderThan)
                            Directory.Delete(folder, true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Verifies the supplied settings can reach the bucket. Throws on failure.</summary>
        public async Task TestConnectionAsync(R2StorageSettings settings)
        {
            if (settings == null || string.IsNullOrWhiteSpace(settings.AccessKeyId) || string.IsNullOrWhiteSpace(settings.SecretAccessKey))
                throw new ArgumentException("Access Key ID and Secret Access Key are required.");

            var serviceUrl = FirstNonEmpty(settings.ServiceUrl, ConfigurationManager.AppSettings[ServiceUrlSettingName]);
            var bucket = FirstNonEmpty(settings.BucketName, ConfigurationManager.AppSettings[BucketNameSettingName]);
            if (string.IsNullOrWhiteSpace(serviceUrl) || string.IsNullOrWhiteSpace(bucket))
                throw new ArgumentException("Service URL and Bucket Name are required.");

            using (var client = BuildClient(settings.AccessKeyId.Trim(), settings.SecretAccessKey.Trim(), serviceUrl.Trim()))
            {
                await client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket.Trim(), MaxKeys = 1 }).ConfigureAwait(false);
            }
        }

        public string GetPublicFileUrl(string objectKey)
        {
            if (string.IsNullOrWhiteSpace(objectKey))
            {
                return null;
            }

            if (Uri.IsWellFormedUriString(objectKey, UriKind.Absolute))
            {
                return objectKey;
            }

            return $"{GetRequiredSetting(PublicBaseUrlSettingName).TrimEnd('/')}/{NormalizeObjectKey(objectKey)}";
        }

        public string GetSecureFileUrl(string objectKey)
        {
            return GetSecureFileUrl(objectKey, TimeSpan.FromMinutes(GetSignedUrlMinutes()));
        }

        public string GetSecureFileUrl(string objectKey, TimeSpan expiresIn)
        {
            if (string.IsNullOrWhiteSpace(objectKey))
            {
                return null;
            }

            if (Uri.IsWellFormedUriString(objectKey, UriKind.Absolute))
            {
                return objectKey;
            }

            using (var lease = CreateLease())
            {
                var request = new GetPreSignedUrlRequest
                {
                    BucketName = lease.BucketName,
                    Key = NormalizeObjectKey(objectKey),
                    Verb = HttpVerb.GET,
                    Expires = DateTime.UtcNow.Add(expiresIn)
                };

                return lease.Client.GetPreSignedURL(request);
            }
        }

        public void Dispose()
        {
            // Clients are created per operation; nothing is held between calls.
        }

        private async Task PutObjectAsync(string localFilePath, string objectKey, string safeFileName)
        {
            using (var lease = CreateLease())
            using (var stream = File.OpenRead(localFilePath))
            {
                var request = new PutObjectRequest
                {
                    BucketName = lease.BucketName,
                    Key = objectKey,
                    InputStream = stream,
                    ContentType = GetContentType(safeFileName),
                    AutoCloseStream = false,
                    DisablePayloadSigning = true,
                    UseChunkEncoding = false
                };

                await lease.Client.PutObjectAsync(request).ConfigureAwait(false);
            }
        }

        private static string ValidateUploadSource(string localFilePath, string fileName)
        {
            if (string.IsNullOrWhiteSpace(localFilePath))
            {
                throw new ArgumentException("A local file path is required.", nameof(localFilePath));
            }

            if (!File.Exists(localFilePath))
            {
                throw new FileNotFoundException("The selected file could not be found.", localFilePath);
            }

            EnsureFileSizeIsAllowed(localFilePath);

            return SanitizeFileName(string.IsNullOrWhiteSpace(fileName)
                ? Path.GetFileName(localFilePath)
                : fileName);
        }

        /// <summary>Resolves credentials at call time: DPAPI store first, then NEXORA_R2_* environment variables.</summary>
        private ClientLease CreateLease()
        {
            R2StorageSettings stored;
            try
            {
                stored = _credentialStore.Read();
            }
            catch (InvalidOperationException ex)
            {
                throw new CloudStorageNotConfiguredException(
                    "The saved cloud storage credentials could not be read on this computer. Please enter them again.", ex);
            }

            var accessKeyId = stored?.AccessKeyId;
            var secretAccessKey = stored?.SecretAccessKey;

            if (string.IsNullOrWhiteSpace(accessKeyId) || string.IsNullOrWhiteSpace(secretAccessKey))
            {
                accessKeyId = Environment.GetEnvironmentVariable("NEXORA_R2_ACCESS_KEY_ID");
                secretAccessKey = Environment.GetEnvironmentVariable("NEXORA_R2_SECRET_ACCESS_KEY");
            }

            if (string.IsNullOrWhiteSpace(accessKeyId) || string.IsNullOrWhiteSpace(secretAccessKey))
            {
                throw new CloudStorageNotConfiguredException(
                    "Cloud storage is not configured on this computer. Enter the Cloudflare R2 credentials to continue.");
            }

            var serviceUrl = FirstNonEmpty(stored?.ServiceUrl, ConfigurationManager.AppSettings[ServiceUrlSettingName]);
            var bucket = FirstNonEmpty(stored?.BucketName, ConfigurationManager.AppSettings[BucketNameSettingName]);
            if (string.IsNullOrWhiteSpace(serviceUrl) || string.IsNullOrWhiteSpace(bucket))
            {
                throw new CloudStorageNotConfiguredException(
                    "The cloud storage Service URL or Bucket Name is missing. Enter them to continue.");
            }

            return new ClientLease(
                BuildClient(accessKeyId.Trim(), secretAccessKey.Trim(), serviceUrl.Trim()),
                bucket.Trim());
        }

        private static AmazonS3Client BuildClient(string accessKeyId, string secretAccessKey, string serviceUrl)
        {
            var config = new AmazonS3Config
            {
                ServiceURL = serviceUrl.TrimEnd('/'),
                ForcePathStyle = true,
                AuthenticationRegion = "auto"
            };

            return new AmazonS3Client(new BasicAWSCredentials(accessKeyId, secretAccessKey), config);
        }

        private static string FirstNonEmpty(string first, string second)
        {
            return !string.IsNullOrWhiteSpace(first) ? first : second;
        }

        private static bool IsInsidePreviewRoot(string folder)
        {
            var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), PreviewFolderName)).TrimEnd('\\') + "\\";
            return Path.GetFullPath(folder).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetRequiredSetting(string key)
        {
            var value = ConfigurationManager.AppSettings[key];
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ConfigurationErrorsException($"Missing required setting '{key}' in App.config.");
            }

            return value.Trim();
        }

        private static int GetSignedUrlMinutes()
        {
            int minutes;
            return int.TryParse(ConfigurationManager.AppSettings[SignedUrlMinutesSettingName], out minutes) && minutes > 0
                ? minutes
                : 15;
        }

        private static string BuildObjectKey(string folderName, string safeFileName)
        {
            var folder = NormalizeObjectKey(folderName);
            var datedName = $"{DateTime.UtcNow:yyyyMMdd}/{Guid.NewGuid():N}-{safeFileName}";

            return string.IsNullOrWhiteSpace(folder)
                ? datedName
                : $"{folder}/{datedName}";
        }

        private static string NormalizeObjectKey(string value)
        {
            return (value ?? string.Empty)
                .Replace('\\', '/')
                .Trim()
                .Trim('/');
        }

        private static string SanitizeFileName(string fileName)
        {
            var invalidCharacters = Path.GetInvalidFileNameChars();
            var safeCharacters = (fileName ?? "file")
                .Select(ch => invalidCharacters.Contains(ch) ? '_' : ch)
                .ToArray();

            var safeFileName = new string(safeCharacters).Trim();
            return string.IsNullOrWhiteSpace(safeFileName) ? "file" : safeFileName;
        }

        private static void EnsureFileSizeIsAllowed(string localFilePath)
        {
            var fileInfo = new FileInfo(localFilePath);
            if (fileInfo.Length > FileUploadConstraints.MaxFileSizeBytes)
            {
                throw new InvalidOperationException(FileUploadConstraints.BuildFileTooLargeMessage(fileInfo.Name));
            }
        }

        public static string GetContentType(string fileName)
        {
            switch ((Path.GetExtension(fileName) ?? string.Empty).ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                    return "image/jpeg";
                case ".png":
                    return "image/png";
                case ".pdf":
                    return "application/pdf";
                case ".gif":
                    return "image/gif";
                case ".webp":
                    return "image/webp";
                case ".docx":
                    return "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
                case ".xlsx":
                    return "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                default:
                    return "application/octet-stream";
            }
        }
    }
}
