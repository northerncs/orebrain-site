using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OreBrain.Data;

/// <summary>
/// Used only by "dotnet ef migrations add". Migrations are written for SQL Server (the IIS host and SQL Server Express on
/// the owners' PC); the SQLite development database keeps using EnsureCreated (see Seeder). The connection string is a
/// placeholder: creating a migration does not connect.
/// </summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=orebrain_dev;Trusted_Connection=True;TrustServerCertificate=True", x => x.UseNetTopologySuite())
            .Options);
}
