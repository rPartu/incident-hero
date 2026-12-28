using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Tools;

// Formats Loki log lines. Loki returns each line with its structured metadata (the logger's fields),
// and nearly every line arrives as its own stream. Lines from one service with the same level and
// message template (_OriginalFormat_, which the .NET logger exports with every line) fold into one
// entry with a count and the distinct values of its fields. A line without a template folds only
// with lines that read exactly the same.
public static class LogFormatter
{
    public const int LineLimit = 500;
    public const int MaxEntries = 100;
    private const int MaxValues = 3;
    private const int ValueLength = 200;

    private const string Template = "_OriginalFormat_";

    // Fields on every line that say nothing about the event, or repeat another field.
    private static readonly HashSet<string> Noise =
    [
        Template, "service_name", "detected_level", "severity_text", "severity_number", "trace_id", "span_id",
        "flags", "observed_timestamp", "service_instance_id", "telemetry_sdk_language", "telemetry_sdk_name",
        "telemetry_sdk_version", "SpanId", "TraceId", "ParentId", "ConnectionId", "RequestId",
    ];

    public static void Format(JsonElement result, OutputBuilder output)
    {
        var lines = result.EnumerateArray()
            .SelectMany(stream =>
            {
                var labels = stream.GetProperty("stream").EnumerateObject().ToDictionary(label => label.Name, label => label.Value.GetString() ?? "");
                return stream.GetProperty("values").EnumerateArray()
                    .Select(value => new Line(long.Parse(value[0].GetString()!, CultureInfo.InvariantCulture), value[1].GetString() ?? "", labels));
            })
            .OrderByDescending(line => line.Nanoseconds)
            .ToList();

        var entries = lines
            .GroupBy(line => (Service: line.Get("service_name"), Level: line.Get("detected_level"), Key: line.Labels.GetValueOrDefault(Template) ?? "\0" + line.Body))
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.First().Nanoseconds)
            .ToList();

        output.Line(lines.Count >= LineLimit
            ? $"   {lines.Count} lines read, newest first. That is the limit, so more lines matched: count them with count_over_time. Counts below are among the lines read."
            : $"   {lines.Count} lines read, newest first, all that matched.");
        output.Line($"   {entries.Count} distinct messages");

        foreach (var entry in entries.Take(MaxEntries))
        {
            output.Row(FormatEntry(entry.Key.Service, entry.Key.Level, [.. entry]));
        }
        if (entries.Count > MaxEntries)
        {
            output.Omitted(entries.Count - MaxEntries, "distinct messages");
        }
    }

    private static string FormatEntry(string service, string level, IReadOnlyList<Line> lines)
    {
        var newest = lines[0];
        var oldest = lines[^1];
        var when = lines.Count == 1 ? Time(newest) : $"{Time(oldest)}-{Time(newest)}";
        var template = newest.Labels.GetValueOrDefault(Template);

        var text = new List<string>
        {
            $"[{when}] {service} {level} ×{lines.Count}  " + (template is null ? OutputBuilder.Cut(newest.Body, 300) : $"template: {OutputBuilder.Cut(template, 300)}"),
        };
        if (template is not null)
        {
            text.Add($"   newest: {OutputBuilder.Cut(newest.Body, 300)}");
        }

        var fields = lines.SelectMany(line => line.Labels.Keys).Distinct().Where(key => !Noise.Contains(key)).Order(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var values = lines
                .Select(line => line.Labels.GetValueOrDefault(field))
                .OfType<string>()
                .GroupBy(value => value)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToList();
            text.Add(values.Count == 1
                ? $"   {field}: {OutputBuilder.Cut(values[0].Key, ValueLength)}" + (lines.Count > 1 ? $" (all {values[0].Count()})" : "")
                : $"   {field}: {values.Count} distinct: " + string.Join(", ", values.Take(MaxValues).Select(group => $"{OutputBuilder.Cut(group.Key, ValueLength)} ×{group.Count()}")));
        }

        if (newest.Labels.TryGetValue("trace_id", out var traceId) && traceId.Length > 0)
        {
            text.Add($"   trace_id of newest: {traceId}");
        }
        return string.Join('\n', text);
    }

    private static string Time(Line line) => OutputBuilder.Time(DateTimeOffset.FromUnixTimeMilliseconds(line.Nanoseconds / 1_000_000));

    private sealed record Line(long Nanoseconds, string Body, Dictionary<string, string> Labels)
    {
        public string Get(string key) => Labels.GetValueOrDefault(key, "-");
    }
}
