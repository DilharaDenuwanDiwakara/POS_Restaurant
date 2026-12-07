namespace PointOfSale.Core.Interfaces.Services
{
    public interface IConnectionStringProvider
    {
        bool IsConfigured(string profileKey);
        string GetConnectionString();
        string GetConnectionString(string profileKey);
    }
}
