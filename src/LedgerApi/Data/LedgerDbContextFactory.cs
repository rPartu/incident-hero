using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LedgerApi.Data;

// Lets `dotnet ef migrations add` build a DbContext without starting the whole AppHost
// (which is where the real connection string, injected by Aspire, comes from).
public sealed class LedgerDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql("Host=localhost;Database=ledgerdb;Username=postgres;Password=design-time-only");

        return new LedgerDbContext(optionsBuilder.Options);
    }
}
