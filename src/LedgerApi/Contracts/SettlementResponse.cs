using LedgerApi.Data;

namespace LedgerApi.Contracts;

public sealed record SettlementResponse(Guid EntryId, bool Settled, EntryStatus Status);
