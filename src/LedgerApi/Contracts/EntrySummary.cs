using LedgerApi.Data;

namespace LedgerApi.Contracts;

public sealed record EntrySummary(Guid EntryId, string IdempotencyKey, EntryStatus Status);
