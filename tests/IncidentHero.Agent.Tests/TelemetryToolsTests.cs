using System.Net;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Tools;

namespace IncidentHero.Agent.Tests;

public sealed class TelemetryToolsTests
{
    private static readonly IncidentWindow Window = new(Synthetic.Start, Synthetic.Start.AddMinutes(10));

    private static (TelemetryTools Tools, RunRecorder Recorder, FakeHandler Handler) Create(int maxCalls, params (HttpStatusCode, string)[] responses)
    {
        var handler = new FakeHandler(responses);
        var recorder = new RunRecorder();
        return (new TelemetryTools(new GrafanaClient(FakeHandler.Client(handler)), Window, recorder, maxCalls), recorder, handler);
    }

    [Fact]
    public async Task Calls_are_numbered_and_recorded_with_their_output()
    {
        var (tools, recorder, _) = Create(15, (HttpStatusCode.OK, Fixture.Text("prom-range.json")), (HttpStatusCode.OK, Fixture.Text("prom-range.json")));

        var first = await tools.QueryMetrics("up", ct: TestContext.Current.CancellationToken);
        var second = await tools.QueryMetrics("up", "-20m", "-10m", TestContext.Current.CancellationToken);

        Assert.StartsWith("Q1 metrics  up\n   range 10:00:00 to 10:10:00 UTC", first, StringComparison.Ordinal);
        Assert.StartsWith("Q2 metrics  up\n   range 09:50:00 to 10:00:00", second, StringComparison.Ordinal);
        Assert.Equal(["Q1", "Q2"], recorder.Calls.Select(call => call.Id));
        Assert.Equal(second, recorder.OutputOf("Q2"));
        Assert.All(recorder.Calls, call => Assert.Equal("ok", call.Outcome));
    }

    [Fact]
    public async Task A_rejected_query_returns_the_backends_message_and_the_query()
    {
        var (tools, recorder, _) = Create(15, (HttpStatusCode.BadRequest, Fixture.Text("loki-error.txt")));

        var text = await tools.QueryLogs("{service_name=\"ledger-api\" |= \"x\"", ct: TestContext.Current.CancellationToken);

        Assert.Equal("""
            Q1 logs  {service_name="ledger-api" |= "x"
            QUERY ERROR from Loki: parse error at line 0, col 28: syntax error: unexpected |=, expecting } or ,
            The query was not run. Correct it and try again.
            """.ReplaceLineEndings("\n"), text);
        Assert.Equal("query-error", recorder.Calls.Single().Outcome);
    }

    [Fact]
    public async Task An_empty_result_says_no_data_with_the_range()
    {
        var (tools, recorder, _) = Create(15, (HttpStatusCode.OK, Fixture.Text("loki-empty.json")));

        var text = await tools.QueryLogs("{service_name=\"ledger-api\"} | detected_level=\"error\"", ct: TestContext.Current.CancellationToken);

        Assert.EndsWith("No data: the query is valid but matched nothing between 10:00:00 and 10:10:00 UTC.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ERROR", text, StringComparison.Ordinal);
        Assert.Equal("no-data", recorder.Calls.Single().Outcome);
    }

    [Fact]
    public async Task A_log_metric_query_comes_back_as_series()
    {
        var (tools, _, _) = Create(15, (HttpStatusCode.OK, Fixture.Text("loki-metric.json")));

        var text = await tools.QueryLogs("sum by (detected_level) (count_over_time({service_name=\"ledger-api\"}[1m]))", ct: TestContext.Current.CancellationToken);

        Assert.Contains("all with detected_level=info", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_range_error_is_reported_without_calling_grafana()
    {
        var (tools, recorder, handler) = Create(15, (HttpStatusCode.OK, "{}"));

        var text = await tools.QueryMetrics("up", "-3h", null, TestContext.Current.CancellationToken);

        Assert.Contains("RANGE ERROR: the range is 180 minutes", text, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
        Assert.Equal("range-error", recorder.Calls.Single().Outcome);
    }

    [Fact]
    public async Task Past_the_limit_the_tools_refuse()
    {
        var (tools, recorder, handler) = Create(1, (HttpStatusCode.OK, Fixture.Text("prom-range.json")));

        await tools.QueryMetrics("up", ct: TestContext.Current.CancellationToken);
        var text = await tools.QueryMetrics("up", ct: TestContext.Current.CancellationToken);

        Assert.Contains("LIMIT: this run's 1 queries are used up", text, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
        Assert.Equal("limit", recorder.Calls[1].Outcome);
    }

    [Fact]
    public async Task A_trace_id_opens_that_trace()
    {
        var (tools, _, handler) = Create(15, (HttpStatusCode.OK, Fixture.Text("trace.json")));

        var text = await tools.QueryTraces(traceId: "059ae3a394e219e02ed3b2982b0349cb", ct: TestContext.Current.CancellationToken);

        Assert.StartsWith("Q1 trace  traceId=059ae3a394e219e02ed3b2982b0349cb\n   13 spans", text, StringComparison.Ordinal);
        Assert.EndsWith("/api/datasources/proxy/uid/tempo/api/traces/059ae3a394e219e02ed3b2982b0349cb", Assert.Single(handler.Requests).AbsolutePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(QueryOutcome.Timeout, "TIMEOUT after 30 s: narrow the selector or the time range.")]
    [InlineData(QueryOutcome.BackendError, "BACKEND ERROR: Loki answered 502")]
    public void Other_failures_say_which(QueryOutcome outcome, string expected)
    {
        var response = new BackendResponse(Backend.Loki, outcome, outcome == QueryOutcome.BackendError ? "Loki answered 502" : "");

        var (_, text) = TelemetryTools.Describe("Q1 logs  {}", null, response, (_, _) => { }, _ => false);

        Assert.EndsWith(expected, text, StringComparison.Ordinal);
    }
}
