using System;
using PointOfSale.Core.Interfaces.Services;
using PointOfSale.Core.Models.System;

namespace PointOfSale.Infrastructure
{
    public sealed class ActiveDatabaseContext : IActiveDatabaseContext
    {
        private readonly object _syncRoot = new object();
        private DatabaseProfile _activeProfile;
        private long _switchGeneration;

        public ActiveDatabaseContext()
        {
            _activeProfile = new DatabaseProfile("Restaurant", "Restaurant");
        }

        public string ActiveProfileKey
        {
            get { lock (_syncRoot) return _activeProfile.Key; }
        }

        public DatabaseProfile ActiveProfile
        {
            get { lock (_syncRoot) return _activeProfile; }
        }

        public long SwitchGeneration
        {
            get { lock (_syncRoot) return _switchGeneration; }
        }

        public void SwitchTo(DatabaseProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));

            lock (_syncRoot)
            {
                if (string.Equals(_activeProfile.Key, profile.Key, StringComparison.OrdinalIgnoreCase))
                    return;

                _activeProfile = profile;
                checked { _switchGeneration++; }
            }
        }
    }
}
