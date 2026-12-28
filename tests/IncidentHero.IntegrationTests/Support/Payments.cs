namespace IncidentHero.IntegrationTests.Support;

// Sends payments to payments-api and reads its responses, so every test builds the same request
// and checks for a missing body the same way.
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
}

public sealed record PaymentResponse(Guid PaymentId);
