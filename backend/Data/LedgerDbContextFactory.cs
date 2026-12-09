using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ledger.Data;

/// <summary>
/// Design-time factory so `dotnet ef migrations add` builds the model without
/// executing Program.cs (which would run the startup migration loop against a
/// live database). Runtime startup does not use this factory.
/// </summary>
public class LedgerDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var options = new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql(ConnectionStringResolver.Resolve(config))
            .Options;
        return new LedgerDbContext(options);
    }
}
