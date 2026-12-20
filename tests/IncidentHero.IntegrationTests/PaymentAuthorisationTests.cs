namespace IncidentHero.IntegrationTests;

// Checks payments-api asks the payment provider before recording a payment, and records and
// publishes nothing when the provider fails. This class gets its own AppHost, because one test makes the provider fail
// and that must not reach the payments other test classes post.
public sealed class PaymentAuthorisationTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Healthy_provider_authorises_the_payment_once_before_it_is_recorded()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        var idempotencyKey = Guid.NewGuid().ToString();

        using var request = PaymentRequest($"acc-{Guid.NewGuid()}", amountMinor: 700, idempotencyKey);
        using var response = await payments.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey));
    }

    [Fact]
    public async Task Failing_provider_gives_a_server_error_and_records_and_publishes_nothing()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var settlementQueue = await SettlementQueueStats.CreateClientAsync(fixture);
        var accountId = $"acc-{Guid.NewGuid()}";
        var publishedBefore = await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue);

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 503, delayMilliseconds: 0);
        try
        {
            using var request = PaymentRequest(accountId, amountMinor: 900, Guid.NewGuid().ToString());
            using var response = await payments.SendAsync(request);

            Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
            Assert.DoesNotContain("paymentId", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        var balance = await ledger.GetFromJsonAsync<BalanceResponse>($"/accounts/{accountId}/balance");
        Assert.False(balance!.Balances.ContainsKey("GBP"), "The failed payment reached the ledger.");

        // Then one payment with the provider healthy again, so the count below must move by exactly
        // 1: that shows the count is being read, and that the failed payment published nothing.
        using (var healthy = await payments.SendAsync(PaymentRequest($"acc-{Guid.NewGuid()}", amountMinor: 100, Guid.NewGuid().ToString())))
        {
            Assert.Equal(HttpStatusCode.Created, healthy.StatusCode);
        }

        var published = await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue) - publishedBefore;
        Assert.True(published == 1, $"Expected only the healthy payment's PaymentAccepted event, but {published} were published.");
    }

    [Fact]
    public async Task Invalid_payments_never_reach_the_provider()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");

        // Tests in a class run one at a time, so any /authorize request between these two counts
        // came from this test's invalid payments.
        var requestsBefore = await CountAllAuthorizeRequestsAsync(provider);

        // Amount 0, with a key so the provider's request log could show it if it were called.
        var idempotencyKey = Guid.NewGuid().ToString();
        using var zeroAmount = PaymentRequest("acc-1", amountMinor: 0, idempotencyKey);
        using var zeroAmountResponse = await payments.SendAsync(zeroAmount);

        // No Idempotency-Key at all.
        using var missingKey = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Content = JsonContent.Create(new { accountId = "acc-1", amountMinor = 500, currency = "GBP" }),
        };
        using var missingKeyResponse = await payments.SendAsync(missingKey);

        Assert.Equal(HttpStatusCode.BadRequest, zeroAmountResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingKeyResponse.StatusCode);
        Assert.Equal(0, await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey));
        Assert.Equal(requestsBefore, await CountAllAuthorizeRequestsAsync(provider));
    }

    private static HttpRequestMessage PaymentRequest(string accountId, long amountMinor, string idempotencyKey) =>
        new(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", idempotencyKey } },
            Content = JsonContent.Create(new { accountId, amountMinor, currency = "GBP" }),
        };

    // Every /authorize request the provider has seen, whatever its key.
    private static async Task<int> CountAllAuthorizeRequestsAsync(HttpClient provider)
    {
        using var log = System.Text.Json.JsonDocument.Parse(await provider.GetStringAsync("/__admin/requests"));
        return log.RootElement.EnumerateArray()
            .Count(entry => entry.GetProperty("Request").GetProperty("Path").GetString() == "/authorize");
    }

    private sealed record BalanceResponse(string AccountId, Dictionary<string, long> Balances);
}
