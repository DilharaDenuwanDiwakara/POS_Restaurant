using System.Threading.Tasks;
using PointOfSale.Core.Models.System;

namespace PointOfSale.Core.Interfaces.Services
{
    public interface IDatabaseProfileConfigurationService
    {
        Task TestConnectionAsync(DatabaseConnectionSettings settings);
        Task SaveAndActivateAsync(DatabaseConnectionSettings settings);
    }
}
