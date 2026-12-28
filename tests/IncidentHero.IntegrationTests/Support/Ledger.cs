namespace IncidentHero.IntegrationTests.Support;

// Reads and changes ledger-api's entries and balances directly, so tests can check what a payment
// left in the ledger, or set up an entry payments-api would have written.
public static class Ledger
{
    public static async Task<BalanceResponse> GetBalanceAsync(this HttpClient ledger, string accountId)
    {
        var balance = await ledger.GetFromJsonAsync<BalanceResponse>($"/accounts/{accountId}/balance", TestContext.Current.CancellationToken);
        Assert.NotNull(balance);
        return balance;
    }

    public static async Task<EntryResponse> GetEntryAsync(this HttpClient ledger, Guid paymentId)
    {
        var entry = await ledger.GetFromJsonAsync<EntryResponse>($"/entries/{paymentId}", TestContext.Current.CancellationToken);
        Assert.NotNull(entry);
        return entry;
    }

    // Posts an entry straight to ledger-api, as payments-api does before authorising a payment.
    public static async Task<EntryResponse> PostEntryAsync(
        this HttpClient ledger, string? accountId = null, long amountMinor = 500, string? idempotencyKey = null)
    {
        using var response = await ledger.PostAsJsonAsync(
            "/entries",
            new { idempotencyKey = idempotencyKey ?? Guid.NewGuid().ToString(), accountId = accountId ?? Payments.NewAccountId(), amountMinor, currency = "GBP" },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadEntryAsync();
    }

    // The entry recorded under an idempotency key, whatever its status, or null when there is none.
    public static async Task<EntryResponse?> FindEntryAsync(this HttpClient ledger, string idempotencyKey)
    {
        foreach (var status in new[] { "Pending", "Completed", "Voiding", "Voided" })
        {
            var entries = await ledger.GetFromJsonAsync<EntrySummary[]>(
                $"/entries?status={status}&olderThanSeconds=0", TestContext.Current.CancellationToken);
            if (entries!.FirstOrDefault(e => e.IdempotencyKey == idempotencyKey) is { } found)
            {
                return await ledger.GetEntryAsync(found.EntryId);
            }
        }

        return null;
    }

    public static async Task<HttpStatusCode> MoveEntryAsync(this HttpClient ledger, Guid entryId, string status)
    {
        using var response = await ledger.PostAsJsonAsync(
            $"/entries/{entryId}/status", new { status }, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    public static async Task<EntryResponse> ReadEntryAsync(this HttpResponseMessage response)
    {
        var entry = await response.Content.ReadFromJsonAsync<EntryResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(entry);
        return entry;
    }
}

public sealed record BalanceResponse(string AccountId, Dictionary<string, long> Balances);

public sealed record EntryResponse(Guid EntryId, bool Settled, string Status);

public sealed record EntrySummary(Guid EntryId, string IdempotencyKey, string Status);
