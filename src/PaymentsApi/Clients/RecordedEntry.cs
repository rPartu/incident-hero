namespace PaymentsApi.Clients;

// An entry as ledger-api stored it. Status is its status name: Pending, Completed, Voiding or Voided.
public sealed record RecordedEntry(Guid EntryId, string Status);
