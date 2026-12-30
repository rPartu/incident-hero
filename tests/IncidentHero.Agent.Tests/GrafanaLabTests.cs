using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using IncidentHero.Agent.Agents.Investigator.Tools;
using IncidentHero.Agent.Incident;
using IncidentHero.Agent.Runs;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace IncidentHero.Agent.Tests;

// The agent's tools against a real lab, started through the AppHost: that the lab's MCP server offers
// them, and that our default arguments work with it. What the server and the backends do with a query
// is theirs to test. Needs Docker, not Ollama.
public sealed class GrafanaLabTests(GrafanaLabTests.Lab lab) : IClassFixture<GrafanaLabTests.Lab>
{
    // Services export metrics about once a minute, so the first series can take a while to land.
    private static readonly TimeSpan TelemetryTimeout = TimeSpan.FromMinutes(3);

    // One lab for the class, with a few payments sent so every backend has something to return.
    public sealed class Lab : IAsyncLifetime
    {
        private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

        private DistributedApplication _app = null!;

        public GrafanaMcp Grafana { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.IncidentHero_AppHost>(["--environment=Testing"]);
            _app = await appHost.BuildAsync().WaitAsync(StartTimeout);
            await _app.StartAsync().WaitAsync(StartTimeout);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("payments-api").WaitAsync(StartTimeout);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("settlement-worker").WaitAsync(StartTimeout);
            await _app.ResourceNotifications.WaitForResourceHealthyAsync("grafana-mcp").WaitAsync(StartTimeout);

            // The window ends a little ahead, so telemetry that lands while a test waits is inside it.
            var window = IncidentWindow.Ending(DateTimeOffset.UtcNow.AddMinutes(5), TimeSpan.FromMinutes(15));
            var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri(_app.GetEndpoint("grafana-mcp", "mcp"), "/mcp") });
            Grafana = await GrafanaMcp.ConnectAsync(transport, window, TestContext.Current.CancellationToken);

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
            await Grafana.DisposeAsync();
            await _app.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("query_prometheus", "expr", "sum by (service_name, http_route) (http_server_request_duration_seconds_count)", "/payments")]
    [InlineData("list_prometheus_metric_names", "regex", "http_server.*", "http_server_request_duration_seconds_count")]
    [InlineData("query_loki_logs", "logql", """{service_name="payments-api"} | detected_level="info" | drop exception_stacktrace""", "/payments")]
    [InlineData("search_tempo_traces", "query", """{span.http.route="/payments"} | select(resource.service.name, name)""", "POST /payments")]
    public async Task A_query_with_our_defaults_finds_the_payments(string tool, string argument, string query, string expected) =>
        await UntilFoundAsync(tool, argument, query, expected);

    [Fact]
    public async Task A_trace_from_a_search_can_be_opened()
    {
        var search = await UntilFoundAsync("search_tempo_traces", "query", """{span.http.route="/payments"}""", "traceID");
        var traceId = search.Split("\"traceID\":\"")[1].Split('"')[0];

        await UntilFoundAsync("get_tempo_trace", "trace_id", traceId, "/authorize");
    }

    // Repeats a call until its output has the expected text: telemetry takes a while to arrive, and
    // Grafana can still be starting, since the lab only waits for the services.
    private async Task<string> UntilFoundAsync(string name, string argument, string value, string expected)
    {
        var tool = new InvestigatorTool(lab.Grafana.Tools.Single(tool => tool.Function.Name == name), new RunRecorder(), maxCalls: 1000);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var output = (string)(await tool.InvokeAsync(new AIFunctionArguments { [argument] = value }, TestContext.Current.CancellationToken))!;
            if (output.Contains(expected, StringComparison.Ordinal))
            {
                return output;
            }
            Assert.True(waited.Elapsed < TelemetryTimeout, $"Waited {TelemetryTimeout.TotalMinutes} minutes for {expected}:\n{output}");
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        }
    }
}
