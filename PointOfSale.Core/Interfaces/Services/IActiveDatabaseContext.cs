using PointOfSale.Core.Models.System;

namespace PointOfSale.Core.Interfaces.Services
{
    public interface IActiveDatabaseContext
    {
        string ActiveProfileKey { get; }
        DatabaseProfile ActiveProfile { get; }
        long SwitchGeneration { get; }

        void SwitchTo(DatabaseProfile profile);
    }
}
