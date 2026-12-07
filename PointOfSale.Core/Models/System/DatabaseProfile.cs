namespace PointOfSale.Core.Models.System
{
    public sealed class DatabaseProfile
    {
        public DatabaseProfile(string key, string displayName)
        {
            Key = key;
            DisplayName = displayName;
        }

        public string Key { get; }
        public string DisplayName { get; }

        public override string ToString()
        {
            return DisplayName;
        }
    }
}
