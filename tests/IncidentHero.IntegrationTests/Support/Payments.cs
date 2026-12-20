namespace IncidentHero.IntegrationTests.Support;

// Sends payments to payments-api and reads payments-api's and ledger-api's responses, so every test
// builds the same request and checks for a missing body the same way.
public static class Payments
{
    // A fresh account per payment, so a balance holds only the test's own payments.
    public static string NewAccountId() => $"acc-{Guid.NewGuid()}";

    public static HttpRequestMessage Request(string? accountId = null, long amountMinor = 500, string? idempotencyKey = null) =>
        new(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", idempotencyKey ?? Guid.NewGuid().ToString() } },
            Content = JsonContent.Create(new { accountId = accountId ?? NewAccountId(), amountMinor, currency = "GBP" }),
        };

    public static async Task<PaymentResponse> ReadPaymentAsync(this HttpResponseMessage response)
    {
        var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(payment);
        return payment;
    }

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

    public static async Task<EntryResponse> ReadEntryAsync(this HttpResponseMessage response)
    {
        var entry = await response.Content.ReadFromJsonAsync<EntryResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(entry);
        return entry;
    }
}

public sealed record PaymentResponse(Guid PaymentId);

public sealed record BalanceResponse(string AccountId, Dictionary<string, long> Balances);

public sealed record EntryResponse(Guid EntryId, bool Settled);
