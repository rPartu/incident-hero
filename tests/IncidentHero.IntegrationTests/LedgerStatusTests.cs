namespace IncidentHero.IntegrationTests;

// Moves entries straight through ledger-api's status endpoint. payments-api completes an entry once
// the provider authorises it, and the reconciler voids one that stayed pending; both rely on a move
// being refused once someone else has moved the entry.
[Collection<SharedLab>]
public sealed class LedgerStatusTests(AppHostFixture fixture)
{
    private const int RacingMovesOfEachKind = 20;

    [Fact]
    public async Task A_new_entry_is_pending()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        var entry = await ledger.PostEntryAsync();

        Assert.Equal("Pending", entry.Status);
        Assert.Equal("Pending", (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Fact]
    public async Task A_pending_entry_can_be_completed()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();

        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entry.EntryId, "Completed"));

        Assert.Equal("Completed", (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Fact]
    public async Task A_pending_entry_can_be_voided_through_voiding()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();

        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entry.EntryId, "Voiding"));
        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entry.EntryId, "Voided"));

        Assert.Equal("Voided", (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Fact]
    public async Task An_entry_being_voided_cannot_be_completed()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();
        await ledger.MoveEntryAsync(entry.EntryId, "Voiding");

        Assert.Equal(HttpStatusCode.Conflict, await ledger.MoveEntryAsync(entry.EntryId, "Completed"));

        // The lab's reconciler may already have finished voiding it.
        Assert.NotEqual("Completed", (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Theory]
    [InlineData("Voided")]
    [InlineData("Pending")]
    public async Task A_pending_entry_cannot_skip_or_stay_in_place(string status)
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();

        Assert.Equal(HttpStatusCode.Conflict, await ledger.MoveEntryAsync(entry.EntryId, status));

        Assert.Equal("Pending", (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Fact]
    public async Task A_completed_entry_cannot_be_voided()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();
        await ledger.MoveEntryAsync(entry.EntryId, "Completed");

        Assert.Equal(HttpStatusCode.Conflict, await ledger.MoveEntryAsync(entry.EntryId, "Voiding"));
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Voided")]
    public async Task Repeating_a_move_succeeds_without_changing_the_entry(string status)
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();
        if (status == "Voided")
        {
            await ledger.MoveEntryAsync(entry.EntryId, "Voiding");
        }

        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entry.EntryId, status));
        Assert.Equal(HttpStatusCode.OK, await ledger.MoveEntryAsync(entry.EntryId, status));

        Assert.Equal(status, (await ledger.GetEntryAsync(entry.EntryId)).Status);
    }

    [Fact]
    public async Task Moving_an_unknown_entry_is_not_found()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        Assert.Equal(HttpStatusCode.NotFound, await ledger.MoveEntryAsync(Guid.NewGuid(), "Completed"));
    }

    [Fact]
    public async Task Racing_completes_and_voids_leave_one_winner()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();

        var moves = Enumerable.Range(0, RacingMovesOfEachKind)
            .SelectMany(_ => new[] { "Completed", "Voiding" })
            .Select(async status => (status, code: await ledger.MoveEntryAsync(entry.EntryId, status)));
        var results = await Task.WhenAll(moves);

        // Repeats of the winning move succeed too, so the winner is whichever kind got any success.
        var winners = results.Where(r => r.code == HttpStatusCode.OK).Select(r => r.status).Distinct().ToArray();
        var winner = Assert.Single(winners);
        Assert.All(results.Where(r => r.status != winner), r => Assert.Equal(HttpStatusCode.Conflict, r.code));
        // A Voiding winner may already have been finished by the lab's reconciler.
        var final = (await ledger.GetEntryAsync(entry.EntryId)).Status;
        Assert.Contains(final, winner == "Completed" ? ["Completed"] : new[] { "Voiding", "Voided" });
    }

    [Fact]
    public async Task Only_completed_entries_count_toward_the_balance()
    {
        var accountId = Payments.NewAccountId();
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var completed = await ledger.PostEntryAsync(accountId, amountMinor: 1250);
        await ledger.MoveEntryAsync(completed.EntryId, "Completed");
        await ledger.PostEntryAsync(accountId, amountMinor: 300);
        var voided = await ledger.PostEntryAsync(accountId, amountMinor: 500);
        await ledger.MoveEntryAsync(voided.EntryId, "Voiding");
        await ledger.MoveEntryAsync(voided.EntryId, "Voided");

        Assert.Equal(1250, (await ledger.GetBalanceAsync(accountId)).Balances["GBP"]);
    }

    [Fact]
    public async Task A_pending_entry_cannot_be_settled()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var entry = await ledger.PostEntryAsync();

        using var response = await ledger.PostAsync($"/entries/{entry.EntryId}/settle", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False((await ledger.GetEntryAsync(entry.EntryId)).Settled);
    }

    [Fact]
    public async Task Listing_by_status_and_age_finds_only_old_enough_entries()
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var pending = await ledger.PostEntryAsync();
        var completed = await ledger.PostEntryAsync();
        await ledger.MoveEntryAsync(completed.EntryId, "Completed");

        var anyAge = await ListAsync(ledger, "Pending", olderThanSeconds: 0);
        var anHourOld = await ListAsync(ledger, "Pending", olderThanSeconds: 3600);

        var listed = Assert.Single(anyAge, e => e.EntryId == pending.EntryId);
        Assert.Equal("Pending", listed.Status);
        Assert.False(string.IsNullOrEmpty(listed.IdempotencyKey));
        Assert.DoesNotContain(anyAge, e => e.EntryId == completed.EntryId);
        Assert.DoesNotContain(anHourOld, e => e.EntryId == pending.EntryId);
    }

    [Theory]
    [InlineData("status=Pending&olderThanSeconds=-1")]
    [InlineData("status=Lost&olderThanSeconds=0")]
    public async Task Listing_with_a_negative_age_or_unknown_status_is_rejected(string query)
    {
        using var ledger = fixture.App.CreateHttpClient("ledger-api");

        using var response = await ledger.GetAsync($"/entries?{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<EntrySummary[]> ListAsync(HttpClient ledger, string status, int olderThanSeconds)
    {
        var entries = await ledger.GetFromJsonAsync<EntrySummary[]>(
            $"/entries?status={status}&olderThanSeconds={olderThanSeconds}", TestContext.Current.CancellationToken);
        Assert.NotNull(entries);
        return entries;
    }
}
