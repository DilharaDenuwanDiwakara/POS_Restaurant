using System;
using System.Data.SqlClient;
using PointOfSale.Core.Interfaces.Services;

namespace PointOfSale.Infrastructure
{
    public class DatabaseConnection
    {
        private readonly IConnectionStringProvider _connectionStringProvider;

        public DatabaseConnection()
            : this(new ConnectionStringProvider(new ActiveDatabaseContext(), new DpapiConnectionProfileStore()))
        {
        }

        public DatabaseConnection(IConnectionStringProvider connectionStringProvider)
        {
            _connectionStringProvider = connectionStringProvider ?? throw new ArgumentNullException(nameof(connectionStringProvider));
        }

        public SqlConnection GetConnection()
        {
            return new SqlConnection(_connectionStringProvider.GetConnectionString());
        }
    }
}
