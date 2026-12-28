using System.Text.Json;

namespace IncidentHero.Agent.Tests.Support;

// Builds backend responses in the shapes recorded in Fixtures/, for cases the dev lab doesn't show
// under normal load: floods of one message, repeated failing calls.
public static class Synthetic
{
    public static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    // Loki streams, one line each, as Loki returns lines that carry structured metadata.
    public static JsonElement LokiStreams(IEnumerable<(int Second, string Body, Dictionary<string, string> Labels)> lines) =>
        Fixture.Parse(JsonSerializer.Serialize(lines.Select(line => new
        {
            stream = line.Labels,
            values = new[] { new[] { ((Start.ToUnixTimeMilliseconds() + line.Second * 1000L) * 1_000_000).ToString(System.Globalization.CultureInfo.InvariantCulture), line.Body } },
        })));

    public static Dictionary<string, string> Labels(string service, string level, string? template, params (string Key, string Value)[] fields)
    {
        var labels = new Dictionary<string, string> { ["service_name"] = service, ["detected_level"] = level, ["flags"] = "1", ["span_id"] = "abc" };
        if (template is not null)
        {
            labels["_OriginalFormat_"] = template;
        }
        foreach (var (key, value) in fields)
        {
            labels[key] = value;
        }
        return labels;
    }

    // A Tempo trace (/api/traces/<id>) with base64 span IDs, as Tempo returns it.
    public static JsonElement Trace(string service, IEnumerable<(string Id, string Parent, string Name, string Kind, int StartMs, int EndMs, string? ErrorType)> spans) =>
        Fixture.Parse(JsonSerializer.Serialize(new
        {
            batches = new[]
            {
                new
                {
                    resource = new { attributes = new[] { new { key = "service.name", value = new { stringValue = service } } } },
                    scopeSpans = new[]
                    {
                        new
                        {
                            spans = spans.Select(span => new
                            {
                                spanId = Id(span.Id),
                                parentSpanId = span.Parent.Length == 0 ? "" : Id(span.Parent),
                                name = span.Name,
                                kind = "SPAN_KIND_" + span.Kind.ToUpperInvariant(),
                                startTimeUnixNano = Nanos(span.StartMs),
                                endTimeUnixNano = Nanos(span.EndMs),
                                attributes = new[] { new { key = "server.port", value = new { intValue = "9091" } } },
                                status = span.ErrorType is null ? new { code = "", message = "" } : new { code = "STATUS_CODE_ERROR", message = span.ErrorType },
                                events = new[] { new { name = "exception", attributes = new[] { new { key = "exception.type", value = new { stringValue = span.ErrorType ?? "" } } } } }.Take(span.ErrorType is null ? 0 : 1),
                            }),
                        },
                    },
                },
            },
        }));

    private static string Id(string name) => Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(name.PadRight(8, '0')[..8]));

    private static string Nanos(int ms) => ((Start.ToUnixTimeMilliseconds() + ms) * 1_000_000L).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
