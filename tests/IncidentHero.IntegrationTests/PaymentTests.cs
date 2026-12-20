namespace IncidentHero.IntegrationTests;

// Posts payments through payments-api and checks the result in ledger-api, the same path as the
// manual checks in requests.http.
public sealed class PaymentTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Payment_is_added_to_the_account_balance()
    {
        var accountId = Payments.NewAccountId();
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var request = Payments.Request(accountId, amountMinor: 1250);
        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual(Guid.Empty, (await response.ReadPaymentAsync()).PaymentId);
        Assert.Equal(1250, (await ledger.GetBalanceAsync(accountId)).Balances["GBP"]);
    }

    [Fact]
    public async Task Zero_amount_payment_is_rejected()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");

        using var request = Payments.Request(amountMinor: 0);
        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Repeated_payment_with_the_same_idempotency_key_counts_once_in_the_balance()
    {
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var firstRequest = Payments.Request(accountId, amountMinor: 500, idempotencyKey);
        using var firstResponse = await payments.SendAsync(firstRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        using var secondRequest = Payments.Request(accountId, amountMinor: 500, idempotencyKey);
        using var secondResponse = await payments.SendAsync(secondRequest, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);

        Assert.Equal(500, (await ledger.GetBalanceAsync(accountId)).Balances["GBP"]);
    }

    [Fact]
    public async Task Settling_a_payment_marks_its_entry_settled()
    {
        var paymentId = await PostPaymentAsync();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var response = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.ReadEntryAsync()).Settled);
    }

    [Fact]
    public async Task Settling_a_payment_twice_succeeds_and_stays_settled()
    {
        var paymentId = await PostPaymentAsync();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var firstResponse = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        using var secondResponse = await ledger.PostAsync($"/entries/{paymentId}/settle", content: null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.True((await secondResponse.ReadEntryAsync()).Settled);
    }

    [Fact]
    public async Task Settling_an_unknown_payment_returns_404()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var response = await ledger.PostAsync($"/entries/{Guid.NewGuid()}/settle", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Posting_a_payment_eventually_settles_the_ledger_entry()
    {
        var paymentId = await PostPaymentAsync();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        // settlement-worker consumes the PaymentAccepted event and settles the entry asynchronously.
        await Eventually.UntilAsync(
            $"payment {paymentId} to be settled",
            async () => (await ledger.GetEntryAsync(paymentId)).Settled);
    }

    private async Task<Guid> PostPaymentAsync()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var request = Payments.Request();
        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadPaymentAsync()).PaymentId;
    }
}
