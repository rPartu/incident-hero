using LedgerApi.Data;

namespace LedgerApi.Contracts;

public sealed record EntryResponse(Guid EntryId, EntryStatus Status);
