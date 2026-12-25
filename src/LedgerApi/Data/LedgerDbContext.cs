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

            // Stored as text so rows read clearly in psql and in traced SQL.
            entry.Property(e => e.Status).HasConversion<string>();
            entry.HasIndex(e => new { e.Status, e.CreatedAtUtc });
        });
    }
}
