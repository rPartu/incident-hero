using System.Globalization;

namespace IncidentHero.Agent.Telemetry;

// The time range of one query.
public sealed record QueryRange(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Length => End - Start;

    // About 60 points over the range, never finer than 15 s (services export metrics once a minute).
    public TimeSpan Step => TimeSpan.FromSeconds(Math.Max(15, Math.Ceiling(Length.TotalSeconds / 60)));

    public override string ToString() => $"{Time(Start)} to {Time(End)}";

    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}
