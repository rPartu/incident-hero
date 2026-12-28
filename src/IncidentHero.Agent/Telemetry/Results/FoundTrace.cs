using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// One trace from a TraceQL search, with the spans that matched. Tempo returns only the first few of
// them, so MatchedSpans can be higher than the number of Spans.
public sealed record FoundTrace(
    string Id, string RootService, string RootName, double DurationMs, DateTimeOffset Start, long MatchedSpans, List<FoundSpan> Spans)
{
    // Reads the "traces" of a Tempo search.
    public static List<FoundTrace> ReadAll(JsonElement traces) =>
        [.. traces.EnumerateArray().Select(Read)];

    private static FoundTrace Read(JsonElement trace)
    {
        // A search that groups its spans gives one set per group; they are read as one list.
        var spanSets = ReadSpanSets(trace).ToList();
        return new FoundTrace(
            FullId(TempoJson.Text(trace, "traceID")),
            TempoJson.Text(trace, "rootServiceName"),
            TempoJson.Text(trace, "rootTraceName"),
            TempoJson.Number(trace, "durationMs"),
            UnixTime.FromNanoseconds(TempoJson.Number(trace, "startTimeUnixNano")),
            spanSets.Sum(set => TempoJson.Number(set, "matched")),
            [.. spanSets.SelectMany(set => TempoJson.List(set, "spans")).Select(FoundSpan.Read)]);
    }

    // Tempo has returned a single "spanSet", and now returns a list of "spanSets".
    private static IEnumerable<JsonElement> ReadSpanSets(JsonElement trace) =>
        trace.TryGetProperty("spanSet", out var single) && !trace.TryGetProperty("spanSets", out _)
            ? [single]
            : TempoJson.List(trace, "spanSets");

    // Tempo's search drops leading zeros from trace IDs; log lines carry all 32 characters. With the
    // full form everywhere, an ID copied from one result matches the others.
    private static string FullId(string id) => id.ToLowerInvariant().PadLeft(32, '0');
}
