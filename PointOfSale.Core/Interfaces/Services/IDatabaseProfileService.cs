using System.Collections.Generic;
using PointOfSale.Core.Models.System;

namespace PointOfSale.Core.Interfaces.Services
{
    public interface IDatabaseProfileService
    {
        IReadOnlyList<DatabaseProfile> Profiles { get; }
        bool IsConfigured(string profileKey);
        void SelectProfile(string profileKey);
    }
}
