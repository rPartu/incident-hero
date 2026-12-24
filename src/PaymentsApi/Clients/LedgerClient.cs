using System.Net;

namespace PaymentsApi.Clients;

// Calls ledger-api. The base address is set to the service discovery name in Program.cs, and
// ServiceDefaults adds the standard resilience handler (timeouts, retries, circuit breaker).
public sealed class LedgerClient(HttpClient http)
{
    // Records a pending entry and returns the entry stored under the key: the new one, or the one
    // an earlier attempt recorded, with its current status. Returns null when ledger-api says the
    // idempotency key was already used for a different entry (409). Any other failure throws.
    public async Task<RecordedEntry?> RecordEntryAsync(
        string idempotencyKey, string accountId, long amountMinor, string currency, CancellationToken cancellationToken)
    {
        var request = new LedgerEntryRequest(idempotencyKey, accountId, amountMinor, currency);
        using var response = await http.PostAsJsonAsync("/entries", request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<RecordedEntry>(cancellationToken);
    }

    // Moves the entry to a new status ("Completed", "Voiding" or "Voided"). Returns false when
    // ledger-api refuses the move because the entry is in a status it can't move from (409), which
    // means someone else moved it first. Any other failure throws.
    public async Task<bool> MoveAsync(Guid entryId, string status, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync($"/entries/{entryId}/status", new { status }, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    // Entries that have had the status for longer than the given age.
    public async Task<IReadOnlyList<ListedEntry>> ListAsync(string status, TimeSpan olderThan, CancellationToken cancellationToken)
    {
        var entries = await http.GetFromJsonAsync<ListedEntry[]>(
            $"/entries?status={status}&olderThanSeconds={(int)olderThan.TotalSeconds}", cancellationToken);
        return entries!;
    }

    private sealed record LedgerEntryRequest(string IdempotencyKey, string AccountId, long AmountMinor, string Currency);
}

// Status is the entry's status name in ledger-api: Pending, Completed, Voiding or Voided.
public sealed record RecordedEntry(Guid EntryId, string Status);

public sealed record ListedEntry(Guid EntryId, string IdempotencyKey, string Status);
