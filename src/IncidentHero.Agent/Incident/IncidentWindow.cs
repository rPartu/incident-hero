namespace IncidentHero.Agent.Incident;

// The time range under investigation, and the baseline: the same length immediately before it.
// Fixed once per run, so every query in a run sees the same window.
public sealed record IncidentWindow(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Length => End - Start;
    public DateTimeOffset BaselineStart => Start - Length;

    public static IncidentWindow Ending(DateTimeOffset end, TimeSpan length) => new(end - length, end);

    public override string ToString() => $"{Format(Start)} to {Format(End)}";

    public string Baseline => $"{Format(BaselineStart)} to {Format(Start)}";

    // The one format for times, in queries too. Whole seconds: the MCP server refuses the fractions that
    // .NET's own round-trip format writes.
    public static string Format(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
}
