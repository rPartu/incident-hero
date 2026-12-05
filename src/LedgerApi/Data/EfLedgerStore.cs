using Microsoft.EntityFrameworkCore;

namespace LedgerApi.Data;

public sealed class EfLedgerStore(LedgerDbContext context) : ILedgerStore
{
    public LedgerEntry GetOrAdd(LedgerEntry entry)
    {
        var existing = context.Entries.SingleOrDefault(e => e.IdempotencyKey == entry.IdempotencyKey);
        if (existing is not null)
        {
            return existing;
        }

        context.Entries.Add(entry);
        try
        {
            context.SaveChanges();
            return entry;
        }
        catch (DbUpdateException)
        {
            // Another request won the race on the IdempotencyKey unique index between our check and our insert.
            context.Entry(entry).State = EntityState.Detached;
            return context.Entries.Single(e => e.IdempotencyKey == entry.IdempotencyKey);
        }
    }

    public LedgerEntry? TryGet(Guid entryId) => context.Entries.SingleOrDefault(e => e.Id == entryId);

    public LedgerEntry? MarkSettled(Guid entryId)
    {
        var entry = context.Entries.SingleOrDefault(e => e.Id == entryId);
        if (entry is null)
        {
            return null;
        }

        if (entry.SettledAtUtc is not null)
        {
            return entry;
        }

        var settled = entry with { SettledAtUtc = DateTimeOffset.UtcNow };
        context.Entry(entry).CurrentValues.SetValues(settled);
        context.SaveChanges();
        return settled;
    }

    public IReadOnlyDictionary<string, long> GetBalances(string accountId) =>
        context.Entries
            .Where(e => e.AccountId == accountId)
            .GroupBy(e => e.Currency)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.AmountMinor));
}
