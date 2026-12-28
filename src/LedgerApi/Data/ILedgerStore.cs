namespace LedgerApi.Data;

// Where ledger entries live, backed by Postgres through LedgerDbContext.
public interface ILedgerStore
{
    // Records the entry unless one already exists for its idempotency key.
    // Returns whichever entry is stored under that key: the new one, or the one recorded earlier.
    LedgerEntry GetOrAdd(LedgerEntry entry);

    // Sum of the account's completed entries per currency. Empty when the account has none.
    IReadOnlyDictionary<string, long> GetBalances(string accountId);

    // Moves the entry from one status to another in a single UPDATE, so two callers can't both move
    // it out of the same status. Returns the entry as stored afterwards: its status is `to` if this
    // call moved it or it was already there, and anything else means the move was refused.
    // Returns null when there's no entry with that id.
    LedgerEntry? Move(Guid entryId, EntryStatus from, EntryStatus to);

    // Marks a completed entry as settled; settling an already-settled entry succeeds without
    // changing it. Returns the entry as stored afterwards, which stays unsettled if it isn't
    // completed. Returns null when there's no entry with that id.
    LedgerEntry? MarkSettled(Guid entryId);

    // Entries with the given status created before the given time, oldest first.
    IReadOnlyList<LedgerEntry> List(EntryStatus status, DateTimeOffset createdBefore);

    // Returns null when there's no entry with that id.
    LedgerEntry? TryGet(Guid entryId);
}
