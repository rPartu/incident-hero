using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Tools;

// Formats Tempo's answers: a TraceQL search as a list of traces with the spans that matched, and one
// trace as an indented tree of its spans.
public static class TraceFormatter
{
    public const int SearchLimit = 20;
    public const int SpansPerTrace = 5;
    private const int ValueLength = 300;
    private const int SameSiblingsShown = 3;

    // Span attributes about the connection rather than the operation: addresses and ports on the
    // local side, sizes, driver details. Left out of a trace tree to keep it readable; a search can
    // still filter on them.
    private static readonly string[] NoisyAttributePrefixes =
        ["network.", "client.", "db.npgsql.", "messaging.message.", "url.scheme", "http.request.method"];

    // Tempo's search drops leading zeros from trace IDs; log lines carry all 32 characters. Printing
    // the full form everywhere means an ID copied from one result matches the others.
    public static string FullTraceId(string id) => id.ToLowerInvariant().PadLeft(32, '0');

    public static void FormatSearch(JsonElement traces, OutputBuilder output)
    {
        var list = traces.EnumerateArray().ToList();
        output.Line($"   {list.Count} traces" + (list.Count >= SearchLimit ? $" (the limit; more may match: narrow the query)" : "") + ", longest first");

        foreach (var trace in list.OrderByDescending(t => t.TryGetProperty("durationMs", out var d) ? d.GetDouble() : 0).ThenBy(t => t.GetProperty("traceID").GetString(), StringComparer.Ordinal))
        {
            var lines = new List<string>
            {
                $"trace {FullTraceId(trace.GetProperty("traceID").GetString()!)}  root {Text(trace, "rootServiceName")}: {Text(trace, "rootTraceName")}  "
                + $"{OutputBuilder.Milliseconds(trace.TryGetProperty("durationMs", out var duration) ? duration.GetDouble() : 0)}  started {OutputBuilder.Time(FromNanoseconds(Text(trace, "startTimeUnixNano")))}",
            };
            var spanSets = trace.TryGetProperty("spanSets", out var sets) ? sets.EnumerateArray().ToList()
                : trace.TryGetProperty("spanSet", out var set) ? [set] : [];
            foreach (var spanSet in spanSets)
            {
                var spans = spanSet.TryGetProperty("spans", out var s) ? s.EnumerateArray().ToList() : [];
                var matched = spanSet.TryGetProperty("matched", out var m) ? m.GetInt32() : spans.Count;
                lines.Add($"   {matched} spans matched" + (matched > spans.Count ? $", {spans.Count} shown" : ""));
                foreach (var span in spans)
                {
                    var attributes = Attributes(span);
                    var service = attributes.GetValueOrDefault("service.name", "?");
                    attributes.Remove("service.name");
                    var name = span.TryGetProperty("name", out var n) ? $" \"{n.GetString()}\"" : "";
                    var ms = double.Parse(Text(span, "durationNanos", "0"), CultureInfo.InvariantCulture) / 1e6;
                    lines.Add($"   - {service}{name} {OutputBuilder.Milliseconds(ms)}" + (attributes.Count > 0 ? "  " + Join(attributes) : ""));
                }
            }
            output.Row(string.Join('\n', lines));
        }
    }

    public static void FormatTrace(JsonElement trace, OutputBuilder output)
    {
        var spans = new List<Span>();
        var batches = trace.TryGetProperty("batches", out var b) ? b : trace.GetProperty("resourceSpans");
        foreach (var batch in batches.EnumerateArray())
        {
            var service = Attributes(batch.GetProperty("resource")).GetValueOrDefault("service.name", "?");
            var scopes = batch.TryGetProperty("scopeSpans", out var s) ? s : batch.GetProperty("instrumentationLibrarySpans");
            foreach (var span in scopes.EnumerateArray().SelectMany(scope => scope.GetProperty("spans").EnumerateArray()))
            {
                var status = span.TryGetProperty("status", out var st) ? st : default;
                spans.Add(new Span(
                    Hex(Text(span, "spanId")),
                    Hex(Text(span, "parentSpanId")),
                    service,
                    Text(span, "name"),
                    Text(span, "kind").Replace("SPAN_KIND_", "", StringComparison.Ordinal).ToLowerInvariant(),
                    long.Parse(Text(span, "startTimeUnixNano", "0"), CultureInfo.InvariantCulture),
                    long.Parse(Text(span, "endTimeUnixNano", "0"), CultureInfo.InvariantCulture),
                    status.ValueKind == JsonValueKind.Object && status.TryGetProperty("code", out var code) ? code.GetString()!.Replace("STATUS_CODE_", "", StringComparison.Ordinal) : "",
                    status.ValueKind == JsonValueKind.Object && status.TryGetProperty("message", out var message) ? message.GetString() ?? "" : "",
                    Attributes(span),
                    span.TryGetProperty("events", out var events) ? [.. events.EnumerateArray().Select(e => (Text(e, "name"), Attributes(e)))] : []));
            }
        }

        var ids = spans.Select(span => span.Id).ToHashSet();
        var children = spans.ToLookup(span => ids.Contains(span.ParentId) ? span.ParentId : "");
        var roots = children[""].OrderBy(span => span.Start).ToList();
        var traceStart = spans.Count > 0 ? spans.Min(span => span.Start) : 0;
        var traceEnd = spans.Count > 0 ? spans.Max(span => span.End) : 0;

        output.Line($"   {spans.Count} spans, {OutputBuilder.Milliseconds((traceEnd - traceStart) / 1e6)} from first start to last end");
        foreach (var root in roots)
        {
            Write(root, 0);
        }

        void Write(Span span, int depth)
        {
            output.Row(span.Format(depth));
            var kids = children[span.Id].OrderBy(kid => kid.Start).ToList();
            for (var i = 0; i < kids.Count;)
            {
                var run = kids.Skip(i).TakeWhile(kid => kid.Service == kids[i].Service && kid.Name == kids[i].Name).Count();
                if (run > SameSiblingsShown)
                {
                    Write(kids[i], depth + 1);
                    output.Row($"{Indent(depth + 1)}... {run - 2} more {kids[i].Service} \"{kids[i].Name}\" spans like this");
                    Write(kids[i + run - 1], depth + 1);
                }
                else
                {
                    foreach (var kid in kids.Skip(i).Take(run))
                    {
                        Write(kid, depth + 1);
                    }
                }
                i += run;
            }
        }
    }

    private static string Indent(int depth) => new(' ', 3 + depth * 2);

    private sealed record Span(
        string Id, string ParentId, string Service, string Name, string Kind, long Start, long End,
        string Status, string StatusMessage, Dictionary<string, string> Attributes, IReadOnlyList<(string Name, Dictionary<string, string> Attributes)> Events)
    {
        public string Format(int depth)
        {
            var lines = new List<string>
            {
                $"{Indent(depth)}{Service} {Kind} \"{Name}\" {OutputBuilder.Milliseconds((End - Start) / 1e6)}"
                + (Status is "" or "UNSET" ? "" : $" status {Status}") + (StatusMessage.Length > 0 ? $": {OutputBuilder.Cut(StatusMessage, ValueLength)}" : ""),
            };
            var attributes = Attributes
                .Where(a => !NoisyAttributePrefixes.Any(prefix => a.Key.StartsWith(prefix, StringComparison.Ordinal)))
                .ToDictionary();
            if (attributes.Count > 0)
            {
                lines.Add($"{Indent(depth)}  {Join(attributes)}");
            }
            foreach (var (name, eventAttributes) in Events)
            {
                eventAttributes.Remove("exception.stacktrace");
                lines.Add($"{Indent(depth)}  event {name}" + (eventAttributes.Count > 0 ? $": {Join(eventAttributes)}" : ""));
            }
            return string.Join('\n', lines);
        }
    }

    private static string Join(Dictionary<string, string> attributes) =>
        string.Join("  ", attributes.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={OutputBuilder.Cut(a.Value, ValueLength)}"));

    private static Dictionary<string, string> Attributes(JsonElement element)
    {
        var result = new Dictionary<string, string>();
        if (!element.TryGetProperty("attributes", out var attributes))
        {
            return result;
        }
        foreach (var attribute in attributes.EnumerateArray())
        {
            var value = attribute.GetProperty("value");
            var property = value.EnumerateObject().FirstOrDefault();
            result[attribute.GetProperty("key").GetString()!] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? "",
                JsonValueKind.Undefined => "",
                _ => property.Value.GetRawText(),
            };
        }
        return result;
    }

    private static string Text(JsonElement element, string name, string fallback = "") =>
        element.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : value.GetRawText() : fallback;

    // Tempo's trace endpoint gives span IDs in base64; everything else uses hex.
    private static string Hex(string base64) => base64.Length == 0 ? "" : Convert.ToHexStringLower(Convert.FromBase64String(base64));

    private static DateTimeOffset FromNanoseconds(string nanoseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(long.TryParse(nanoseconds, CultureInfo.InvariantCulture, out var ns) ? ns / 1_000_000 : 0);
}
