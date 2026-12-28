namespace PaymentsApi.Clients;

// One entry from ledger-api's list of entries by status and age.
public sealed record ListedEntry(Guid EntryId, string IdempotencyKey, string Status);
