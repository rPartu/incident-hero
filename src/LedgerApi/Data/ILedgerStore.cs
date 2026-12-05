namespace LedgerApi.Data;

// Where ledger entries live, backed by Postgres through LedgerDbContext.
public interface ILedgerStore
{
    // Records the entry unless one already exists for its idempotency key.
    // Returns whichever entry is stored under that key: the new one, or the one recorded earlier.
    LedgerEntry GetOrAdd(LedgerEntry entry);

    // Sum of the account's entries per currency. Empty when the account has no entries.
    IReadOnlyDictionary<string, long> GetBalances(string accountId);
}
