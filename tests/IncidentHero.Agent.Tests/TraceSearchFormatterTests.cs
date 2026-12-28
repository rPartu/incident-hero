using IncidentHero.Agent.Telemetry.Results;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class TraceSearchFormatterTests
{
    [Fact]
    public void A_search_lists_traces_with_full_ids_and_their_matched_spans()
    {
        var output = new OutputBuilder("Q1");
        TraceSearchFormatter.Format(FoundTrace.ReadAll(Fixture.Json("tempo-search.json").GetProperty("traces")), output);
        var text = output.ToString();

        // Tempo dropped the leading zero; the printed ID matches what log lines carry.
        Assert.Contains("trace 059ae3a394e219e02ed3b2982b0349cb  root load-generator: POST", text, StringComparison.Ordinal);
        Assert.Contains("\n   4 spans matched, 2 shown\n", text, StringComparison.Ordinal);
        Assert.Contains("- ledger-api 1.0 ms  db.system.name=postgresql", text, StringComparison.Ordinal);
    }
}
