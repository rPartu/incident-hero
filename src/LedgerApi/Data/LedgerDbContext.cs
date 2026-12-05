using Microsoft.EntityFrameworkCore;

namespace LedgerApi.Data;

public sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options) : DbContext(options)
{
    public DbSet<LedgerEntry> Entries => Set<LedgerEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LedgerEntry>(entry =>
        {
            entry.ToTable("entries");
            entry.HasKey(e => e.Id);
            entry.HasIndex(e => e.AccountId);
            entry.HasIndex(e => e.CreatedAtUtc);
            entry.HasIndex(e => e.IdempotencyKey).IsUnique();
        });
    }
}
