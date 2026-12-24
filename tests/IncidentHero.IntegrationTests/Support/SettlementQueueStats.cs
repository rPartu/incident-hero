using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace IncidentHero.IntegrationTests.Support;

// Reads how many messages have been published to the settlement queue, from RabbitMQ's management
// API. A test can't read PaymentAccepted events off the queue itself, because settlement-worker
// consumes them, but the management API counts every publish.
// RabbitMQ refreshes these counts about every 5 s, and lists a new queue only after its first
// refresh, so callers read a steady count: two readings taken longer than that apart that agree.
public static class SettlementQueueStats
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan SteadyTimeout = TimeSpan.FromSeconds(60);

    public static async Task<HttpClient> CreateClientAsync(AppHostFixture fixture)
    {
        // The AMQP connection string carries the generated credentials, which the management API
        // accepts too.
        var connectionString = await fixture.App.GetConnectionStringAsync("rabbitmq", TestContext.Current.CancellationToken);
        var credentials = Uri.UnescapeDataString(new Uri(connectionString!).UserInfo);

        var client = new HttpClient { BaseAddress = fixture.App.GetEndpoint("rabbitmq", "management") };
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
        return client;
    }

    public static async Task<long> GetSteadyPublishedCountAsync(HttpClient management)
    {
        // No reading yet, so the first check only records one, and every comparison is between
        // readings an interval apart.
        long? previous = null, steady = null;
        await Eventually.UntilAsync(
            "the settlement queue's publish count to settle",
            async () =>
            {
                var current = await GetPublishedCountAsync(management);
                steady = current is not null && current == previous ? current : null;
                previous = current;
                return steady is not null;
            },
            SteadyTimeout,
            RefreshInterval);
        return steady!.Value;
    }

    // Null while the management API doesn't list the queue yet.
    private static async Task<long?> GetPublishedCountAsync(HttpClient management)
    {
        // %2F is the default virtual host, "/".
        using var response = await management.GetAsync("/api/queues/%2F/settlement", TestContext.Current.CancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        using var queue = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return queue.RootElement.TryGetProperty("message_stats", out var stats) && stats.TryGetProperty("publish", out var publish)
            ? publish.GetInt64()
            : 0;
    }
}
