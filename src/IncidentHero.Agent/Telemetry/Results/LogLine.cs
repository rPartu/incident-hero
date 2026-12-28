using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// One log line. Loki returns the logger's fields (structured metadata) and the stream's labels
// together, so Fields holds both.
public sealed record LogLine(DateTimeOffset Time, string Body, Dictionary<string, string> Fields)
{
    // The .NET logger sends every line's message template along with it, in this field.
    public const string TemplateField = "_OriginalFormat_";

    public string Service => Fields.GetValueOrDefault("service_name", "-");
    public string Level => Fields.GetValueOrDefault("detected_level", "-");
    public string? Template => Fields.GetValueOrDefault(TemplateField);
    public string? TraceId => Fields.GetValueOrDefault("trace_id");

    // Reads the "result" of a Loki log query: a list of streams, each with its own lines.
    public static List<LogLine> ReadAll(JsonElement streams)
    {
        var lines = new List<LogLine>();
        foreach (var stream in streams.EnumerateArray())
        {
            var fields = stream.GetProperty("stream").EnumerateObject()
                .ToDictionary(field => field.Name, field => field.Value.GetString() ?? "");

            // Each value is a pair: the time in nanoseconds, then the line.
            foreach (var value in stream.GetProperty("values").EnumerateArray())
            {
                var nanoseconds = long.Parse(value[0].GetString()!, CultureInfo.InvariantCulture);
                lines.Add(new LogLine(UnixTime.FromNanoseconds(nanoseconds), value[1].GetString() ?? "", fields));
            }
        }
        return lines;
    }
}
