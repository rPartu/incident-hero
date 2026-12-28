using IncidentHero.Agent.Telemetry.Results;

namespace IncidentHero.Agent.Tools.Formatting;

// Log lines that say the same thing: one service, one level, and one message template. A line
// without a template only joins lines that read exactly the same.
public sealed record LogGroup(string Service, string Level, string? Template, List<LogLine> Lines)
{
    public LogLine Newest => Lines[0];
    public LogLine Oldest => Lines[^1];

    // Folds lines into groups, the largest first. Within a group the newest line comes first.
    public static List<LogGroup> Fold(IEnumerable<LogLine> lines) =>
        [.. lines
            .OrderByDescending(line => line.Time)
            .GroupBy(line => (line.Service, line.Level, line.Template, Body: line.Template is null ? line.Body : null))
            .Select(group => new LogGroup(group.Key.Service, group.Key.Level, group.Key.Template, [.. group]))
            .OrderByDescending(group => group.Lines.Count)
            .ThenByDescending(group => group.Newest.Time)];
}
