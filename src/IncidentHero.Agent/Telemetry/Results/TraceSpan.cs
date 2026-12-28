using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// One span of a whole trace. ParentId is empty for the root.
public sealed record TraceSpan(
    string Id, string ParentId, string Service, string Name, string Kind, DateTimeOffset Start, DateTimeOffset End,
    string Status, string StatusMessage, Dictionary<string, string> Attributes, List<SpanEvent> Events)
{
    // Reads a trace from Tempo: batches (one per service instance) of scopes (one per
    // instrumentation library) of spans.
    public static List<TraceSpan> ReadAll(JsonElement trace)
    {
        var spans = new List<TraceSpan>();
        foreach (var batch in TempoJson.List(trace, "batches"))
        {
            var service = TempoJson.Attributes(batch.GetProperty("resource")).GetValueOrDefault("service.name", "?");
            spans.AddRange(TempoJson.List(batch, "scopeSpans")
                .SelectMany(scope => TempoJson.List(scope, "spans"))
                .Select(span => Read(span, service)));
        }
        return spans;
    }

    private static TraceSpan Read(JsonElement span, string service)
    {
        var (status, statusMessage) = ReadStatus(span);
        return new TraceSpan(
            HexId(TempoJson.Text(span, "spanId")),
            HexId(TempoJson.Text(span, "parentSpanId")),
            service,
            TempoJson.Text(span, "name"),
            TempoJson.Text(span, "kind").Replace("SPAN_KIND_", "", StringComparison.Ordinal).ToLowerInvariant(),
            UnixTime.FromNanoseconds(TempoJson.Number(span, "startTimeUnixNano")),
            UnixTime.FromNanoseconds(TempoJson.Number(span, "endTimeUnixNano")),
            status,
            statusMessage,
            TempoJson.Attributes(span),
            [.. TempoJson.List(span, "events").Select(e => new SpanEvent(TempoJson.Text(e, "name"), TempoJson.Attributes(e)))]);
    }

    // Status is "OK", "ERROR", or empty when the service didn't set one.
    private static (string Status, string Message) ReadStatus(JsonElement span)
    {
        if (!span.TryGetProperty("status", out var status))
        {
            return ("", "");
        }
        var code = TempoJson.Text(status, "code").Replace("STATUS_CODE_", "", StringComparison.Ordinal);
        return (code == "UNSET" ? "" : code, TempoJson.Text(status, "message"));
    }

    // A whole trace has its span IDs in base64; everything else uses hex.
    private static string HexId(string base64) => Convert.ToHexStringLower(Convert.FromBase64String(base64));
}
