using System;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.Infrastructure
{
    public static class RuntimeConnectionProvider
    {
        private static IConnectionStringProvider _provider;

        public static void Configure(IConnectionStringProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            _provider = provider;
        }

        public static string GetConnectionString()
        {
            var provider = _provider;
            if (provider == null)
                throw new InvalidOperationException("The runtime connection provider has not been configured.");

            return provider.GetConnectionString();
        }
    }
}
