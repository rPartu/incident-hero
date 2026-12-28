namespace IncidentHero.IntegrationTests;

// Checks payments-api asks the payment provider before recording a payment, and records and
// publishes nothing when the provider fails. This class gets its own AppHost, because one test
// makes the provider fail and that must not reach the payments other test classes post.
public sealed class PaymentAuthorisationTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Healthy_provider_authorises_the_payment_once()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        var idempotencyKey = Guid.NewGuid().ToString();

        using var request = Payments.Request(amountMinor: 700, idempotencyKey: idempotencyKey);
        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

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
        var accountId = Payments.NewAccountId();
        var publishedBefore = await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue);

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 503, delayMilliseconds: 0);
        try
        {
            using var request = Payments.Request(accountId, amountMinor: 900);
            using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
            Assert.DoesNotContain("paymentId", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        var balance = await ledger.GetBalanceAsync(accountId);
        Assert.False(balance.Balances.ContainsKey("GBP"), "The failed payment reached the ledger.");

        // Then one payment with the provider healthy again, so the count below must move by exactly
        // 1: that shows the count is being read, and that the failed payment published nothing.
        using (var healthy = await payments.SendAsync(Payments.Request(amountMinor: 100), TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, healthy.StatusCode);
        }

        var published = await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue) - publishedBefore;
        Assert.True(published == 1, $"Expected only the healthy payment's PaymentAccepted event, but {published} were published.");
    }

    [Fact]
    public async Task A_retry_after_the_provider_failed_completes_the_pending_payment_once()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 503, delayMilliseconds: 0);
        try
        {
            using var failed = await payments.SendAsync(Payments.Request(accountId, 400, idempotencyKey), TestContext.Current.CancellationToken);
            Assert.True((int)failed.StatusCode >= 500, $"Got {failed.StatusCode}.");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        var pending = await ledger.FindEntryAsync(idempotencyKey);
        Assert.Equal("Pending", pending?.Status);

        using var retried = await payments.SendAsync(Payments.Request(accountId, 400, idempotencyKey), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(pending!.EntryId, (await retried.ReadPaymentAsync()).PaymentId);
        Assert.Equal(400, (await ledger.GetBalanceAsync(accountId)).Balances["GBP"]);
    }

    [Fact]
    public async Task Invalid_payments_never_reach_the_provider()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");

        // Tests in a class run one at a time, so any /authorize request between these two counts
        // came from this test's invalid payments.
        var requestsBefore = await ProviderAdmin.CountAllAuthorizeRequestsAsync(provider);

        // Amount 0, with a key so the provider's request log could show it if it were called.
        var idempotencyKey = Guid.NewGuid().ToString();
        using var zeroAmount = Payments.Request(amountMinor: 0, idempotencyKey: idempotencyKey);
        using var zeroAmountResponse = await payments.SendAsync(zeroAmount, TestContext.Current.CancellationToken);

        // No Idempotency-Key at all.
        using var missingKey = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Content = JsonContent.Create(new { accountId = "acc-1", amountMinor = 500, currency = "GBP" }),
        };
        using var missingKeyResponse = await payments.SendAsync(missingKey, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, zeroAmountResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingKeyResponse.StatusCode);
        Assert.Equal(0, await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey));
        Assert.Equal(requestsBefore, await ProviderAdmin.CountAllAuthorizeRequestsAsync(provider));
    }
}
