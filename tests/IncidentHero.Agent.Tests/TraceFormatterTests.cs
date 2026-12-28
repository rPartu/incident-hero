using IncidentHero.Agent.Telemetry.Results;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class TraceFormatterTests
{
    [Fact]
    public void A_search_lists_traces_with_full_ids_and_their_matched_spans()
    {
        var output = new OutputBuilder("Q1");
        TraceSearchFormatter.Format(FoundTrace.ReadAll(Fixture.Json("tempo-search.json").GetProperty("traces")), output);
        var text = output.ToString();

        // Tempo dropped the leading zero; the printed ID matches what log lines carry.
        Assert.Contains("trace 059ae3a394e219e02ed3b2982b0349cb  root load-generator: POST", text, StringComparison.Ordinal);
        Assert.Contains("- ledger-api 1.0 ms  db.system.name=postgresql", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trace_prints_as_a_tree_from_parent_span_ids()
    {
        var output = new OutputBuilder("Q1");
        TraceTreeFormatter.Format(TraceSpan.ReadAll(Fixture.Json("trace.json")), output);
        var text = output.ToString();
        var lines = text.Split('\n');

        var root = Array.FindIndex(lines, line => line.StartsWith("   load-generator client \"POST\"", StringComparison.Ordinal));
        Assert.True(root >= 0, text);
        Assert.Contains(lines, line => line.StartsWith("     payments-api server \"POST /payments\"", StringComparison.Ordinal));
        Assert.Contains("http.route=/payments", text, StringComparison.Ordinal);
        Assert.DoesNotContain("telemetry.sdk", text, StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_three_like_siblings_collapse_and_keep_their_exception()
    {
        var spans = new List<(string, string, string, string, int, int, string?)> { ("root", "", "POST /payments", "server", 0, 50_000, null) };
        spans.AddRange(Enumerable.Range(0, 5).Select(i => ($"call{i}", "root", "POST", "client", i * 10_000, i * 10_000 + 10_000, (string?)"TaskCanceledException")));

        var output = new OutputBuilder("Q1");
        TraceTreeFormatter.Format(TraceSpan.ReadAll(Synthetic.Trace("payments-api", spans)), output);
        var text = output.ToString();

        Assert.Contains("... 3 more payments-api \"POST\" spans like this", text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split('\n').Count(line => line.Contains("client \"POST\" 10000 ms status ERROR: TaskCanceledException", StringComparison.Ordinal)));
        Assert.Contains("event exception: exception.type=TaskCanceledException", text, StringComparison.Ordinal);
    }
}
