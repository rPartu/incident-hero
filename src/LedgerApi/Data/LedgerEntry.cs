namespace LedgerApi.Data;

public sealed record LedgerEntry(
    Guid Id, string IdempotencyKey, string AccountId, long AmountMinor, string Currency, DateTimeOffset CreatedAtUtc,
    EntryStatus Status, DateTimeOffset? SettledAtUtc = null);
