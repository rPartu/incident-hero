using IncidentHero.Agent.Telemetry.Results;

namespace IncidentHero.Agent.Tools.Formatting;

// Writes the traces a search found, longest first, each with the spans that matched. When more match
// than the limit, Tempo returns some of them, not the longest, and the text says so:
//
//   trace 059ae3a394e219e02ed3b2982b0349cb  root load-generator: POST  14 ms  started 10:00:00
//      4 spans matched, 1 shown
//      - ledger-api 1.0 ms  db.system.name=postgresql
public static class TraceSearchFormatter
{
    // How many traces, and how many matching spans of each, a search asks Tempo for.
    public const int TraceLimit = 20;
    public const int SpansPerTrace = 5;

    public static void Format(List<FoundTrace> traces, OutputBuilder output)
    {
        if (traces.Count == 0)
        {
            return;
        }
        var limit = traces.Count >= TraceLimit ? ", the limit. More may match, and slower ones may be missing: raise the duration filter to find them" : "";
        output.Line($"   {traces.Count} traces, longest first{limit}");

        foreach (var trace in traces.OrderByDescending(trace => trace.DurationMs).ThenBy(trace => trace.Id, StringComparer.Ordinal))
        {
            output.Row(FormatTrace(trace));
        }
    }

    private static string FormatTrace(FoundTrace trace)
    {
        var shown = trace.MatchedSpans > trace.Spans.Count ? $", {trace.Spans.Count} shown" : "";
        string[] text =
        [
            $"trace {trace.Id}  root {trace.RootService}: {trace.RootName}  {ValueText.Milliseconds(trace.DurationMs)}  started {ValueText.Time(trace.Start)}",
            $"   {trace.MatchedSpans} spans matched{shown}",
            .. trace.Spans.Select(FormatSpan),
        ];
        return string.Join('\n', text);
    }

    private static string FormatSpan(FoundSpan span)
    {
        var name = span.Name.Length > 0 ? $" \"{span.Name}\"" : "";
        return $"   - {span.Service}{name} {ValueText.Milliseconds(span.DurationMs)}  {AttributeText.Join(span.Attributes)}".TrimEnd();
    }
}
