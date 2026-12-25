using System.Text.Json;

namespace IncidentHero.IntegrationTests.Support;

// Queries the lab's telemetry through Grafana's datasource proxy, as the runbooks do: LogQL against
// Loki, PromQL against Prometheus, and trace lookups against Tempo. Telemetry is exported in batches and takes a moment to
// land, so each check waits for it.
public sealed class Telemetry(HttpClient grafana) : IDisposable
{
    // Loki and Tempo are polled less often than the services, to keep the load on them down.
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    public static Telemetry Create(AppHostFixture fixture) => new(fixture.App.CreateHttpClient("grafana", "grafana"));

    public Task WaitForLogLineAsync(string logQl) =>
        Eventually.UntilAsync(
            $"a log line in Loki for {logQl}",
            async () => HasResults(await GetOrEmptyAsync(
                $"/api/datasources/proxy/uid/loki/loki/api/v1/query_range?query={Uri.EscapeDataString(logQl)}&since=15m")),
            interval: Interval);

    // Waits until an instant PromQL query returns a series whose value satisfies the condition.
    public Task WaitForMetricAsync(string promQl, Func<double, bool> condition, string what) =>
        Eventually.UntilAsync(
            $"{what} in Prometheus for {promQl}",
            async () => Values(await GetOrEmptyAsync(
                $"/api/datasources/proxy/uid/prometheus/api/v1/query?query={Uri.EscapeDataString(promQl)}")).Any(condition),
            interval: Interval);

    // Waits until the trace holds exactly count client spans whose attributes mention urlPath.
    public Task WaitForClientSpansAsync(string traceId, string urlPath, int count) =>
        Eventually.UntilAsync(
            $"{count} client spans to {urlPath} in trace {traceId}",
            async () => CountClientSpans(await GetOrEmptyAsync($"/api/datasources/proxy/uid/tempo/api/traces/{traceId}"), urlPath) == count,
            interval: Interval);

    public void Dispose() => grafana.Dispose();

    // Grafana can still be starting (the fixture waits only for the services), and Tempo answers
    // 404 until the trace arrives: both count as "nothing yet".
    private async Task<string> GetOrEmptyAsync(string url)
    {
        try
        {
            using var response = await grafana.GetAsync(url, TestContext.Current.CancellationToken);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken) : "{}";
        }
        catch (HttpRequestException)
        {
            return "{}";
        }
    }

    private static bool HasResults(string lokiResponse)
    {
        using var json = JsonDocument.Parse(lokiResponse);
        return json.RootElement.TryGetProperty("data", out var data)
            && data.GetProperty("result").GetArrayLength() > 0;
    }

    // The values of an instant query's series. Prometheus sends each one as [time, "value"].
    private static double[] Values(string prometheusResponse)
    {
        using var json = JsonDocument.Parse(prometheusResponse);
        return json.RootElement.TryGetProperty("data", out var data)
            ? data.GetProperty("result").EnumerateArray()
                .Select(series => double.Parse(series.GetProperty("value")[1].GetString()!, System.Globalization.CultureInfo.InvariantCulture))
                .ToArray()
            : [];
    }

    // Counts client spans whose attributes mention urlPath, wherever they sit in Tempo's response.
    private static int CountClientSpans(string tempoTrace, string urlPath)
    {
        using var json = JsonDocument.Parse(tempoTrace);
        return Spans(json.RootElement).Count(span =>
            span.TryGetProperty("kind", out var kind) && kind.GetString() == "SPAN_KIND_CLIENT"
            && span.TryGetProperty("attributes", out var attributes)
            && attributes.GetRawText().Contains(urlPath, StringComparison.Ordinal));
    }

    private static IEnumerable<JsonElement> Spans(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => (element.TryGetProperty("spanId", out _) ? [element] : Enumerable.Empty<JsonElement>())
            .Concat(element.EnumerateObject().SelectMany(property => Spans(property.Value))),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Spans),
        _ => [],
    };
}
