using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Tools;

namespace IncidentHero.Agent.Tests;

// The three tools against a real lab, started through the AppHost: one query of each kind that should
// return data, and one broken query of each kind that should return the backend's error. Needs
// Docker, not Ollama. Uses Grafana's port 3000, so stop the dev lab first.
public sealed class GrafanaLabTests(GrafanaLabTests.Lab lab) : IClassFixture<GrafanaLabTests.Lab>
{
    // Services export metrics about once a minute, so the first series can take a while to land.
    private static readonly TimeSpan TelemetryTimeout = TimeSpan.FromMinutes(3);

    private readonly RunRecorder _recorder = new();

    // The window ends a little ahead, so telemetry that lands while a test waits is inside it.
    private TelemetryTools Tools => field ??= new TelemetryTools(
        new GrafanaClient(lab.Grafana), IncidentWindow.Ending(DateTimeOffset.UtcNow.AddMinutes(5), TimeSpan.FromMinutes(15)), _recorder, maxCalls: 1000);

    // One lab for the class, with a few payments sent so every backend has something to return.
    public sealed class Lab : IAsyncLifetime
    {
        private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

        private DistributedApplication _app = null!;

        public HttpClient Grafana { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.IncidentHero_AppHost>(["--environment=Testing"]);
            _app = await appHost.BuildAsync().WaitAsync(StartTimeout);
            await _app.StartAsync().WaitAsync(StartTimeout);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("payments-api").WaitAsync(StartTimeout);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("settlement-worker").WaitAsync(StartTimeout);
            Grafana = _app.CreateHttpClient("grafana", "grafana");

            using var payments = _app.CreateHttpClient("payments-api");
            for (var i = 0; i < 5; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/payments")
                {
                    Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
                    Content = JsonContent.Create(new { accountId = $"acc-{Guid.NewGuid()}", amountMinor = 500, currency = "GBP" }),
                };
                using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);
                response.EnsureSuccessStatusCode();
            }
        }

        public async ValueTask DisposeAsync()
        {
            Grafana.Dispose();
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Logs_answer_a_log_query_a_metric_query_and_report_a_broken_one()
    {
        var lines = await UntilOkAsync(() => Tools.QueryLogs("""{service_name="payments-api"}"""));
        Assert.Contains("payments-api info", lines, StringComparison.Ordinal);

        var counts = await UntilOkAsync(() => Tools.QueryLogs("""sum by (detected_level) (count_over_time({service_name="payments-api"}[1m]))"""));
        Assert.Contains("series", counts, StringComparison.Ordinal);

        var broken = await Tools.QueryLogs("""{service_name="payments-api" |= "x" """, ct: TestContext.Current.CancellationToken);
        Assert.Contains("QUERY ERROR from Loki: parse error", broken, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metrics_answer_a_query_and_report_a_broken_one()
    {
        // A plain counter: with no load generator and a one-minute export interval, a rate over [1m]
        // can stay empty for minutes.
        var counts = await UntilOkAsync(() => Tools.QueryMetrics("sum by (service_name, http_route) (http_server_request_duration_seconds_count)"));
        Assert.Contains("/payments", counts, StringComparison.Ordinal);

        var broken = await Tools.QueryMetrics("ratee(http_server_request_duration_seconds_count[1m])", ct: TestContext.Current.CancellationToken);
        Assert.Contains("QUERY ERROR from Prometheus:", broken, StringComparison.Ordinal);
        Assert.Contains("ratee", broken, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Traces_answer_a_search_open_a_trace_and_report_a_broken_one()
    {
        var search = await UntilOkAsync(() => Tools.QueryTraces("""{resource.service.name="payments-api" && span.http.route="/payments"}"""));
        var traceId = search.Split('\n').First(line => line.StartsWith("trace ", StringComparison.Ordinal)).Split(' ')[1];

        var tree = await Tools.QueryTraces(traceId: traceId, ct: TestContext.Current.CancellationToken);
        Assert.Contains("payments-api server \"POST /payments\"", tree, StringComparison.Ordinal);

        var broken = await Tools.QueryTraces("""{span.http.route = }""", ct: TestContext.Current.CancellationToken);
        Assert.Contains("QUERY ERROR from Tempo: invalid TraceQL query", broken, StringComparison.Ordinal);
    }

    // Polls a tool until its call comes back "ok" (data, not "no data"), and returns that output.
    // Grafana can still be starting (the lab waits only for the services), so a backend error counts
    // as "not yet" too.
    private async Task<string> UntilOkAsync(Func<Task<string>> call)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var output = await call();
            var outcome = _recorder.Calls.Last().Outcome;
            if (outcome == "ok")
            {
                return output;
            }
            Assert.True(outcome is "no-data" or "backend-error", $"Expected data, or nothing yet, got {outcome}:\n{output}");
            Assert.True(waited.Elapsed < TelemetryTimeout, $"Waited {TelemetryTimeout.TotalMinutes} minutes for data:\n{output}");
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        }
    }
}
