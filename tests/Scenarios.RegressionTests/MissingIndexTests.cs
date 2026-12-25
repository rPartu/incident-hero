// ANSWER-KEY-CANARY 6f53c3a2-492d-4a13-a7d0-a1c4ea363f6b
using System.Text.Json;
using Npgsql;

namespace Scenarios.RegressionTests;

// The missing-index scenario's regression test. ledger-api looks up an entry's idempotency key
// before every insert, so that lookup must use an index: without one, Postgres reads the whole
// entries table each time, and recording an entry gets slower as the ledger grows. The test fills
// the table and asks Postgres for its plan rather than timing requests, so it doesn't depend on how
// fast the machine is. This class gets its own AppHost, so its rows don't reach other tests.
[Trait("Scenario", "missing-index")]
public sealed class MissingIndexTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    // Enough rows that Postgres picks an index whenever one can answer the query.
    private const int Rows = 100_000;

    // The query EF Core sends for GetOrAdd's lookup, as recorded in ledger-api's traces.
    private const string Lookup = """
        SELECT e."Id", e."AccountId", e."AmountMinor", e."CreatedAtUtc", e."Currency", e."IdempotencyKey", e."SettledAtUtc", e."Status"
        FROM entries AS e
        WHERE e."IdempotencyKey" = @key
        LIMIT 2
        """;

    private static readonly string[] TableScans = ["Seq Scan", "Parallel Seq Scan"];

    [Fact]
    public async Task Finding_an_entry_by_idempotency_key_does_not_scan_the_table()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var idempotencyKey = Guid.NewGuid().ToString();

        // One entry through ledger-api first: once it is recorded, ledger-api has created the schema,
        // and its key is a real one to look up.
        using (var response = await ledger.PostAsJsonAsync(
            "/entries",
            new { idempotencyKey, accountId = Payments.NewAccountId(), amountMinor = 500, currency = "GBP" },
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        var connectionString = await fixture.App.GetConnectionStringAsync("ledgerdb", cancellationToken);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, $"""
            INSERT INTO entries ("Id", "IdempotencyKey", "AccountId", "AmountMinor", "Currency", "CreatedAtUtc")
            SELECT gen_random_uuid(), 'bulk-' || n, 'acc-' || (n % 500), 500, 'GBP', now()
            FROM generate_series(1, {Rows}) AS n
            """, cancellationToken);
        // Postgres chooses a plan from its statistics about the table, which ANALYZE brings up to date.
        await ExecuteAsync(connection, "ANALYZE entries", cancellationToken);

        await using var explain = new NpgsqlCommand($"EXPLAIN (FORMAT JSON) {Lookup}", connection);
        explain.Parameters.AddWithValue("key", idempotencyKey);
        var plan = (string)(await explain.ExecuteScalarAsync(cancellationToken))!;

        var scans = PlanNodes(JsonDocument.Parse(plan).RootElement)
            .Where(node => TableScans.Contains(node.GetProperty("Node Type").GetString())
                && node.TryGetProperty("Relation Name", out var relation) && relation.GetString() == "entries")
            .ToArray();
        if (scans is [var scan, ..])
        {
            Assert.Fail($"""
                Postgres finds an entry by its idempotency key with a {scan.GetProperty("Node Type")} on entries, so every lookup reads the whole table. The plan:
                {plan}
                """);
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Every node of an EXPLAIN (FORMAT JSON) plan: the plan is a tree of nodes, each with its child
    // nodes under "Plans".
    private static IEnumerable<JsonElement> PlanNodes(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().SelectMany(PlanNodes);
        }

        var node = element.GetProperty("Plan");
        return Walk(node);

        static IEnumerable<JsonElement> Walk(JsonElement node) =>
            node.TryGetProperty("Plans", out var children)
                ? children.EnumerateArray().SelectMany(Walk).Prepend(node)
                : [node];
    }
}
