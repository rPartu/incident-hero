namespace IncidentHero.IntegrationTests;

// Leaves payments unfinished on purpose, by writing pending entries straight to ledger-api as if
// payments-api had stopped after the provider authorised them, and checks the reconciler voids them
// at the provider and in the ledger. The test lab runs the reconciler every second with a 10 s
// cut-off (see AppHostFixture). This class gets its own AppHost, because one test makes the
// provider's voids fail and that must not reach the other classes' labs.
public sealed class ReconcilerTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    private static readonly TimeSpan VoidDeadline = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task An_entry_left_pending_is_voided_at_the_provider_and_in_the_ledger()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var settlementQueue = await SettlementQueueStats.CreateClientAsync(fixture);
        var publishedBefore = await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue);
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();

        var entry = await ledger.PostEntryAsync(accountId, 800, idempotencyKey);
        await WaitForStatusAsync(ledger, entry.EntryId, "Voided");

        Assert.Equal(1, await ProviderAdmin.CountVoidRequestsAsync(provider, idempotencyKey));
        Assert.False((await ledger.GetBalanceAsync(accountId)).Balances.ContainsKey("GBP"));
        Assert.False((await ledger.GetEntryAsync(entry.EntryId)).Settled);
        Assert.Equal(publishedBefore, await SettlementQueueStats.GetSteadyPublishedCountAsync(settlementQueue));
    }

    [Fact]
    public async Task A_recent_pending_entry_is_left_alone()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        var idempotencyKey = Guid.NewGuid().ToString();

        // Started before the entry is written, so it never under-counts the entry's age.
        var age = System.Diagnostics.Stopwatch.StartNew();
        var entry = await ledger.PostEntryAsync(idempotencyKey: idempotencyKey);
        // Several reconciler runs, inside the 10 s cut-off.
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        var status = (await ledger.GetEntryAsync(entry.EntryId)).Status;
        var voids = await ProviderAdmin.CountVoidRequestsAsync(provider, idempotencyKey);
        // On a loaded machine the calls above can take long enough for the entry to pass the
        // cut-off, and then voiding it is right; the check only holds while it is younger.
        Assert.SkipWhen(age.Elapsed >= AppHostFixture.ReconcilerPendingCutoff, $"The checks took {age.Elapsed}, past the cut-off.");
        Assert.Equal("Pending", status);
        Assert.Equal(0, voids);
    }

    [Fact]
    public async Task A_failed_void_is_retried_until_it_succeeds()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        var idempotencyKey = Guid.NewGuid().ToString();

        var mappingId = await ProviderAdmin.AddVoidMappingAsync(provider, statusCode: 500);
        Guid entryId;
        try
        {
            entryId = (await ledger.PostEntryAsync(idempotencyKey: idempotencyKey)).EntryId;
            await Eventually.UntilAsync(
                "the reconciler to try the void",
                async () => await ProviderAdmin.CountVoidRequestsAsync(provider, idempotencyKey) > 0,
                VoidDeadline);

            Assert.Equal("Voiding", (await ledger.GetEntryAsync(entryId)).Status);
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        var failedAttempts = await ProviderAdmin.CountVoidRequestsAsync(provider, idempotencyKey);
        await WaitForStatusAsync(ledger, entryId, "Voided");
        Assert.True(
            await ProviderAdmin.CountVoidRequestsAsync(provider, idempotencyKey) > failedAttempts,
            "The entry was voided without the provider receiving the void again.");
    }

    [Fact]
    public async Task Voiding_an_orphan_shows_in_the_gauge_and_the_logs()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var telemetry = Telemetry.Create(fixture);
        const string unfinished = """sum({__name__=~"payments_reconciliation_unfinished_entries.*"})""";

        // The void fails until the gauge has been seen counting the entry, so the entry can't
        // finish between two metric exports, however slow the lab is.
        var mappingId = await ProviderAdmin.AddVoidMappingAsync(provider, statusCode: 500);
        Guid entryId;
        try
        {
            entryId = (await ledger.PostEntryAsync()).EntryId;
            await telemetry.WaitForMetricAsync(unfinished, value => value > 0, "an unfinished entry counted");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        await WaitForStatusAsync(ledger, entryId, "Voided");
        await telemetry.WaitForMetricAsync(unfinished, value => value == 0, "no unfinished entries counted");
        await telemetry.WaitForLogLineAsync($$"""{service_name="payments-api"} |= "Entry {{entryId}} voided" """);
    }

    private static Task WaitForStatusAsync(HttpClient ledger, Guid entryId, string status) =>
        Eventually.UntilAsync(
            $"entry {entryId} to be {status}",
            async () => (await ledger.GetEntryAsync(entryId)).Status == status,
            VoidDeadline);
}
