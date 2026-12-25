using Npgsql;

namespace IncidentHero.IntegrationTests;

// What payments-api does when a payment can't finish after its pending entry is recorded, and when
// a client retries a payment that was cancelled. Each test uses its own idempotency key, so the
// shared lab's other payments are untouched.
[Collection<SharedLab>]
public sealed class PaymentRecoveryTests(AppHostFixture fixture)
{
    [Fact]
    public async Task Ledger_failing_after_authorisation_leaves_the_entry_pending_and_publishes_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();

        // Once ledger-api has recorded an entry it has created the schema, so the trigger has a table.
        await ledger.PostEntryAsync();

        // A Postgres trigger that fails only this payment's completion: ledger-api accepts the
        // pending entry, the provider authorises it, and the move to Completed then fails.
        await using var connection = new NpgsqlConnection(await fixture.App.GetConnectionStringAsync("ledgerdb", cancellationToken));
        await connection.OpenAsync(cancellationToken);
        var trigger = $"fail_completion_{Guid.NewGuid():N}";
        await ExecuteAsync(connection, $"""
            CREATE FUNCTION {trigger}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW."IdempotencyKey" = '{idempotencyKey}' AND NEW."Status" = 'Completed' THEN
                    RAISE EXCEPTION 'completion blocked by test';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER {trigger} BEFORE UPDATE ON entries FOR EACH ROW EXECUTE FUNCTION {trigger}();
            """, cancellationToken);
        try
        {
            using var response = await payments.SendAsync(Payments.Request(accountId, 600, idempotencyKey), cancellationToken);

            // payments-api's retries of the failing ledger call outlast the test lab's 10 s cut-off,
            // so the reconciler may claim the entry first, and the answer is then the 409 for a
            // cancelled payment. With the lab's 90 s cut-off it is the 5xx. Either way, no success.
            Assert.True(
                (int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.Conflict,
                $"Got {response.StatusCode}.");
            Assert.DoesNotContain("paymentId", await response.Content.ReadAsStringAsync(cancellationToken), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await ExecuteAsync(connection, $"DROP TRIGGER {trigger} ON entries; DROP FUNCTION {trigger}();", cancellationToken);
        }

        var entry = await ledger.FindEntryAsync(idempotencyKey);
        Assert.NotNull(entry);
        Assert.NotEqual("Completed", entry.Status);
        Assert.False(entry.Settled);
        Assert.False((await ledger.GetBalanceAsync(accountId)).Balances.ContainsKey("GBP"));
    }

    [Theory]
    [InlineData("Voiding")]
    [InlineData("Voided")]
    public async Task A_cancelled_payment_cannot_be_retried_with_its_key(string status)
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        var accountId = Payments.NewAccountId();
        var idempotencyKey = Guid.NewGuid().ToString();
        var entry = await ledger.PostEntryAsync(accountId, 700, idempotencyKey);
        await ledger.MoveEntryAsync(entry.EntryId, "Voiding");
        if (status == "Voided")
        {
            await ledger.MoveEntryAsync(entry.EntryId, "Voided");
        }

        using var response = await payments.SendAsync(Payments.Request(accountId, 700, idempotencyKey), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("new key", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey));
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
