using System.Net;
using IncidentHero.Agent.Telemetry;

namespace IncidentHero.Agent.Tests;

public sealed class GrafanaClientTests
{
    private static readonly DateTimeOffset Start = Synthetic.Start;
    private static readonly DateTimeOffset End = Start.AddMinutes(10);

    [Fact]
    public async Task A_query_only_ever_becomes_the_query_parameter()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """{"status":"success","data":{"resultType":"streams","result":[]}}"""));
        var client = new GrafanaClient(FakeHandler.Client(handler));

        await client.QueryLogsAsync("{x=\"1\"} |= \"http://evil.test/../api/admin\"", Start, End, TimeSpan.FromSeconds(15), 500, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("grafana.test", request.Host);
        Assert.Equal("/api/datasources/proxy/uid/loki/loki/api/v1/query_range", request.AbsolutePath);
        Assert.Contains("query=%7Bx%3D%221%22%7D%20%7C%3D%20%22http%3A%2F%2Fevil.test%2F..%2Fapi%2Fadmin%22", request.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_trace_id_that_is_not_hex_is_refused_without_a_request()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, "{}"));
        var client = new GrafanaClient(FakeHandler.Client(handler));

        var response = await client.GetTraceAsync("../../api/admin", TestContext.Current.CancellationToken);

        Assert.Equal(QueryOutcome.Rejected, response.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "loki-error.txt", QueryOutcome.Rejected, "parse error at line 0, col 28: syntax error: unexpected |=, expecting } or ,")]
    [InlineData(HttpStatusCode.BadRequest, "prom-error.json", QueryOutcome.Rejected, "invalid parameter \"query\": 1:1: parse error: unknown function with name \"ratee\"")]
    [InlineData(HttpStatusCode.BadRequest, "tempo-error.txt", QueryOutcome.Rejected, "invalid TraceQL query: parse error at line 1, col 20: syntax error: unexpected }")]
    [InlineData(HttpStatusCode.BadGateway, "loki-error.txt", QueryOutcome.BackendError, "Loki answered 502")]
    public async Task Backend_answers_map_to_outcomes(HttpStatusCode status, string fixture, QueryOutcome outcome, string message)
    {
        var client = new GrafanaClient(FakeHandler.Client(new FakeHandler((status, Fixture.Text(fixture)))));

        var response = await client.QueryLogsAsync("{x=\"1\"}", Start, End, TimeSpan.FromSeconds(15), 500, TestContext.Current.CancellationToken);

        Assert.Equal(outcome, response.Outcome);
        Assert.Contains(message, response.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_trace_is_not_found()
    {
        var client = new GrafanaClient(FakeHandler.Client(new FakeHandler((HttpStatusCode.NotFound, ""))));

        var response = await client.GetTraceAsync("abcd", TestContext.Current.CancellationToken);

        Assert.Equal(QueryOutcome.NotFound, response.Outcome);
    }
}
