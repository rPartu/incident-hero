namespace IncidentHero.Agent;

// The time range under investigation, and the baseline: the same length immediately before it.
// Fixed once per run, so every query in a run sees the same window.
public sealed record IncidentWindow(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Length => End - Start;
    public DateTimeOffset BaselineStart => Start - Length;

    public static IncidentWindow Ending(DateTimeOffset end, TimeSpan length) => new(end - length, end);

    public override string ToString() => $"{Format(Start)} to {Format(End)}";

    public string Baseline => $"{Format(BaselineStart)} to {Format(Start)}";

    public static string Format(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
}
