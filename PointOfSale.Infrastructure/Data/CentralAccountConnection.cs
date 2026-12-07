using System;
using System.Data.SqlClient;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.Infrastructure
{
    public class CentralAccountConnection
    {
        private readonly IConnectionStringProvider _connectionStringProvider;

        public CentralAccountConnection(IConnectionStringProvider connectionStringProvider)
        {
            _connectionStringProvider = connectionStringProvider ?? throw new ArgumentNullException(nameof(connectionStringProvider));
        }

        public SqlConnection GetConnection()
        {
            return new SqlConnection(_connectionStringProvider.GetConnectionString());
        }
    }
}
