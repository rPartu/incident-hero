namespace IncidentHero.IntegrationTests;

// Posts payments through payments-api and checks the result in ledger-api, the same path as the
// manual checks in requests.http.
public sealed class PaymentTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Payment_is_added_to_the_account_balance()
    {
        // A fresh account per run, so the balance holds only this test's payment.
        var accountId = $"acc-{Guid.NewGuid()}";
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var request = PaymentRequest(accountId, amountMinor: 1250);
        using var response = await payments.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>();
        Assert.NotEqual(Guid.Empty, payment!.PaymentId);

        var balance = await ledger.GetFromJsonAsync<BalanceResponse>($"/accounts/{accountId}/balance");
        Assert.Equal(1250, balance!.Balances["GBP"]);
    }

    [Fact]
    public async Task Zero_amount_payment_is_rejected()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");

        using var request = PaymentRequest("acc-1", amountMinor: 0);
        using var response = await payments.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Repeated_payment_with_the_same_idempotency_key_counts_once_in_the_balance()
    {
        var accountId = $"acc-{Guid.NewGuid()}";
        var idempotencyKey = Guid.NewGuid().ToString();
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var firstRequest = PaymentRequest(accountId, amountMinor: 500, idempotencyKey);
        using var firstResponse = await payments.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        using var secondRequest = PaymentRequest(accountId, amountMinor: 500, idempotencyKey);
        using var secondResponse = await payments.SendAsync(secondRequest);
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);

        var balance = await ledger.GetFromJsonAsync<BalanceResponse>($"/accounts/{accountId}/balance");
        Assert.Equal(500, balance!.Balances["GBP"]);
    }

    [Fact]
    public async Task Settling_a_payment_marks_its_entry_settled()
    {
        var paymentId = await PostPayment();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var response = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settlement = await response.Content.ReadFromJsonAsync<SettlementResponse>();
        Assert.True(settlement!.Settled);
    }

    [Fact]
    public async Task Settling_a_payment_twice_succeeds_and_stays_settled()
    {
        var paymentId = await PostPayment();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var firstResponse = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        using var secondResponse = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var settlement = await secondResponse.Content.ReadFromJsonAsync<SettlementResponse>();
        Assert.True(settlement!.Settled);
    }

    [Fact]
    public async Task Settling_an_unknown_payment_returns_404()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var response = await ledger.PostAsync($"/entries/{Guid.NewGuid()}/settle", content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Posting_a_payment_eventually_settles_the_ledger_entry()
    {
        var paymentId = await PostPayment();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        // settlement-worker consumes the PaymentAccepted event and settles it asynchronously, so poll
        // for it rather than asserting immediately.
        var settled = false;
        for (var attempt = 0; !settled && attempt < 20; attempt++)
        {
            var entry = await ledger.GetFromJsonAsync<SettlementResponse>($"/entries/{paymentId}");
            settled = entry!.Settled;
            if (!settled)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }

        Assert.True(settled);
    }

    private async Task<Guid> PostPayment()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var request = PaymentRequest($"acc-{Guid.NewGuid()}", amountMinor: 500);
        using var response = await payments.SendAsync(request);
        var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>();
        return payment!.PaymentId;
    }

    private static HttpRequestMessage PaymentRequest(string accountId, long amountMinor, string? idempotencyKey = null) =>
        new(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", idempotencyKey ?? Guid.NewGuid().ToString() } },
            Content = JsonContent.Create(new { accountId, amountMinor, currency = "GBP" }),
        };

    private sealed record PaymentResponse(Guid PaymentId);

    private sealed record BalanceResponse(string AccountId, Dictionary<string, long> Balances);

    private sealed record SettlementResponse(Guid EntryId, bool Settled);
}
