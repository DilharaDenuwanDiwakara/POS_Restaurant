namespace PointOfSale.Core.Exception
{
    public enum DatabaseProfileFailureReason
    {
        Missing,
        Unreadable,
        Invalid
    }

    public sealed class DatabaseProfileUnavailableException : System.InvalidOperationException
    {
        public DatabaseProfileUnavailableException(
            string profileKey,
            DatabaseProfileFailureReason reason,
            string message,
            System.Exception innerException = null)
            : base(message, innerException)
        {
            ProfileKey = profileKey;
            Reason = reason;
        }

        public string ProfileKey { get; }
        public DatabaseProfileFailureReason Reason { get; }
    }
}
