using IncidentHero.Agent.Telemetry.Results;

namespace IncidentHero.Agent.Tools.Formatting;

// Writes log lines as one entry per distinct message (see LogGroup), with how often it was logged and
// the values its fields had:
//
//   [10:00:00-10:00:29] ledger-api warn ×30  template: Settle requested for unknown entry {EntryId}
//      newest: Settle requested for unknown entry 9f2c
//      EntryId: 9f2c (all 30)
//      trace_id of newest: 059ae3a394e219e02ed3b2982b0349cb
public static class LogFormatter
{
    // How many lines a log query asks Loki for.
    public const int LineLimit = 500;

    private const int MaxGroups = 100;
    private const int MaxValuesPerField = 3;
    private const int MessageLength = 300;
    private const int ValueLength = 200;

    // Fields left out: they are on every line and say nothing about the event, or the entry already
    // shows them.
    private static readonly HashSet<string> HiddenFields =
    [
        LogLine.TemplateField, "service_name", "detected_level", "severity_text", "severity_number", "trace_id", "span_id",
        "flags", "observed_timestamp", "service_instance_id", "telemetry_sdk_language", "telemetry_sdk_name",
        "telemetry_sdk_version", "SpanId", "TraceId", "ParentId", "ConnectionId", "RequestId",
    ];

    public static void Format(List<LogLine> lines, OutputBuilder output)
    {
        if (lines.Count == 0)
        {
            return;
        }
        var groups = LogGroup.Fold(lines);

        output.Line(lines.Count >= LineLimit
            ? $"   {lines.Count} lines read, newest first. That is the limit, so more lines matched: count them with count_over_time. Counts below are among the lines read."
            : $"   {lines.Count} lines read, newest first, all that matched.");
        output.Line($"   {groups.Count} distinct messages");

        foreach (var group in groups.Take(MaxGroups))
        {
            output.Row(FormatGroup(group));
        }
        if (groups.Count > MaxGroups)
        {
            output.Note($"{groups.Count - MaxGroups} more distinct messages not shown.");
        }
    }

    private static string FormatGroup(LogGroup group)
    {
        var newestMessage = ValueText.Short(group.Newest.Body, MessageLength);
        var title = $"[{FormatTimes(group)}] {group.Service} {group.Level} ×{group.Lines.Count}  ";

        var text = new List<string>();
        if (group.Template is null)
        {
            text.Add(title + newestMessage);
        }
        else
        {
            text.Add($"{title}template: {ValueText.Short(group.Template, MessageLength)}");
            text.Add($"   newest: {newestMessage}");
        }

        text.AddRange(group.Lines
            .SelectMany(line => line.Fields.Keys)
            .Distinct()
            .Where(field => !HiddenFields.Contains(field))
            .Order(StringComparer.Ordinal)
            .Select(field => $"   {field}: {FormatValues(group, field)}"));

        if (!string.IsNullOrEmpty(group.Newest.TraceId))
        {
            text.Add($"   trace_id of newest: {group.Newest.TraceId}");
        }
        return string.Join('\n', text);
    }

    private static string FormatTimes(LogGroup group)
    {
        var newest = ValueText.Time(group.Newest.Time);
        return group.Lines.Count == 1 ? newest : $"{ValueText.Time(group.Oldest.Time)}-{newest}";
    }

    // "9f2c (all 30)" when every line that has the field has the same value, otherwise the commonest
    // values: "4 distinct: 0 ×3, 1 ×3, 2 ×2".
    private static string FormatValues(LogGroup group, string field)
    {
        var values = group.Lines
            .Where(line => line.Fields.ContainsKey(field))
            .CountBy(line => line.Fields[field])
            .OrderByDescending(value => value.Value)
            .ThenBy(value => value.Key, StringComparer.Ordinal)
            .Select(value => (Text: ValueText.Short(value.Key, ValueLength), Count: value.Value))
            .ToList();

        if (values.Count > 1)
        {
            return $"{values.Count} distinct: " + string.Join(", ", values.Take(MaxValuesPerField).Select(value => $"{value.Text} ×{value.Count}"));
        }
        return group.Lines.Count == 1 ? values[0].Text : $"{values[0].Text} (all {values[0].Count})";
    }
}
