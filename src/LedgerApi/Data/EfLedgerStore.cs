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

    public LedgerEntry? TryGet(Guid entryId) => context.Entries.AsNoTracking().SingleOrDefault(e => e.Id == entryId);

    public LedgerEntry? Move(Guid entryId, EntryStatus from, EntryStatus to)
    {
        // The status check is in the UPDATE's WHERE clause, so Postgres decides atomically which of
        // two racing moves wins; the loser updates no row.
        context.Entries
            .Where(e => e.Id == entryId && e.Status == from)
            .ExecuteUpdate(setters => setters.SetProperty(e => e.Status, to));

        return TryGet(entryId);
    }

    public LedgerEntry? MarkSettled(Guid entryId)
    {
        context.Entries
            .Where(e => e.Id == entryId && e.Status == EntryStatus.Completed && e.SettledAtUtc == null)
            .ExecuteUpdate(setters => setters.SetProperty(e => e.SettledAtUtc, DateTimeOffset.UtcNow));

        return TryGet(entryId);
    }

    public IReadOnlyList<LedgerEntry> List(EntryStatus status, DateTimeOffset createdBefore) =>
        context.Entries.AsNoTracking()
            .Where(e => e.Status == status && e.CreatedAtUtc < createdBefore)
            .OrderBy(e => e.CreatedAtUtc)
            .ToList();

    public IReadOnlyDictionary<string, long> GetBalances(string accountId) =>
        context.Entries
            .Where(e => e.AccountId == accountId && e.Status == EntryStatus.Completed)
            .GroupBy(e => e.Currency)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.AmountMinor));
}
