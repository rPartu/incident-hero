using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// The spans of one trace that matched a search. Tempo returns only the first few of them, so Matched
// can be higher than the number of spans here.
public sealed record FoundSpans(int Matched, List<FoundSpan> Spans)
{
    public static FoundSpans Read(JsonElement spanSet)
    {
        List<FoundSpan> spans = [.. TempoJson.List(spanSet, "spans").Select(FoundSpan.Read)];
        var matched = spanSet.TryGetProperty("matched", out var count) ? count.GetInt32() : spans.Count;
        return new FoundSpans(matched, spans);
    }
}
