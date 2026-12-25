namespace IncidentHero.IntegrationTests;

// Posts entries straight to ledger-api. A client that retries after a timeout can send the same
// entry again while the first request is still running, so retries can arrive together.
[Collection<SharedLab>]
public sealed class LedgerIdempotencyTests(AppHostFixture fixture)
{
    private const int ConcurrentRequests = 20;

    [Fact]
    public async Task Retries_that_arrive_together_are_recorded_once()
    {
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        var entryIds = await Task.WhenAll(Enumerable.Range(0, ConcurrentRequests).Select(async _ =>
        {
            using var response = await ledger.PostAsJsonAsync(
                "/entries",
                new { idempotencyKey, accountId, amountMinor = 500, currency = "GBP" },
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.ReadEntryAsync()).EntryId;
        }));

        Assert.Single(entryIds.Distinct());
        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entryIds[0], "Completed"));
        Assert.Equal(500, (await ledger.GetBalanceAsync(accountId)).Balances["GBP"]);
    }
}
