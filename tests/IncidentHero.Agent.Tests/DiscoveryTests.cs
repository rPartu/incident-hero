using IncidentHero.Agent.Telemetry;

namespace IncidentHero.Agent.Tests;

public sealed class DiscoveryTests
{
    [Fact]
    public void Lists_services_fields_metrics_and_trace_attributes_under_the_cap()
    {
        var text = Discovery.Describe(
            new(Backend.Loki, QueryOutcome.Ok, """{"status":"success","data":["ledger-api","payments-api"]}"""),
            new(Backend.Loki, QueryOutcome.Ok, Fixture.Text("df.json")),
            new(Backend.Prometheus, QueryOutcome.Ok, Fixture.Text("prom-names.json")),
            new(Backend.Tempo, QueryOutcome.Ok, Fixture.Text("tempo-tags.json")));

        Assert.True(text.Length <= Discovery.Cap, $"{text.Length} characters");
        Assert.Contains("Services (Loki label service_name): ledger-api, payments-api", text, StringComparison.Ordinal);
        Assert.Contains("http_server_request_duration_seconds_bucket (histogram)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("http_server_request_duration_seconds_count", text, StringComparison.Ordinal);
        Assert.DoesNotContain("otelcol_", text, StringComparison.Ordinal);
        Assert.Contains("span.db.query.text", text, StringComparison.Ordinal);
        Assert.Contains("scope_name", text, StringComparison.Ordinal);
        Assert.DoesNotContain("observed_timestamp", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_backend_that_fails_is_reported_in_its_line()
    {
        var failed = new BackendResponse(Backend.Tempo, QueryOutcome.BackendError, "Tempo answered 502");
        var ok = new BackendResponse(Backend.Loki, QueryOutcome.Ok, """{"data":[],"fields":[],"scopes":[]}""");

        var text = Discovery.Describe(ok, ok, new(Backend.Prometheus, QueryOutcome.Ok, """{"data":[]}"""), failed);

        Assert.Contains("Trace attributes (TraceQL): (couldn't list: BackendError Tempo answered 502)", text, StringComparison.Ordinal);
    }
}
