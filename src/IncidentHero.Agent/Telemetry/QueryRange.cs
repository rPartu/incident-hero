using System.Globalization;
using System.Text.RegularExpressions;

namespace IncidentHero.Agent.Telemetry;

// The time range of one query. The model gives start and end as ISO times or as offsets from the end
// of the incident window ("-20m", "-1h"); leaving both out means the incident window.
public sealed partial record QueryRange(DateTimeOffset Start, DateTimeOffset End)
{
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(2);

    public TimeSpan Length => End - Start;

    // About 60 points over the range, never finer than 15 s (services export metrics once a minute).
    public TimeSpan Step => TimeSpan.FromSeconds(Math.Max(15, Math.Ceiling(Length.TotalSeconds / 60)));

    public override string ToString() => $"{Time(Start)} to {Time(End)}";

    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    // Returns null and an error message when the range can't be used.
    public static QueryRange? Resolve(string? start, string? end, IncidentWindow window, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(start) && string.IsNullOrWhiteSpace(end))
        {
            return new(window.Start, window.End);
        }
        if (!TryParse(end, window.End, window, out var to) || !TryParse(start, to - window.Length, window, out var from))
        {
            error = "start and end take an ISO time such as 2026-12-28T10:00:00Z, or an offset from the end of the incident window such as -20m or -1h.";
            return null;
        }
        if (from >= to)
        {
            error = $"start ({Time(from)}) must be before end ({Time(to)}).";
            return null;
        }
        if (to - from > MaxLength)
        {
            error = $"the range is {(to - from).TotalMinutes:0} minutes; at most {MaxLength.TotalMinutes:0} minutes are allowed in one query.";
            return null;
        }
        return new(from, to);
    }

    private static bool TryParse(string? text, DateTimeOffset fallback, IncidentWindow window, out DateTimeOffset time)
    {
        time = fallback;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }
        var offset = OffsetPattern().Match(text.Trim());
        if (offset.Success)
        {
            var amount = int.Parse(offset.Groups[1].Value, CultureInfo.InvariantCulture);
            time = window.End - (offset.Groups[2].Value == "h" ? TimeSpan.FromHours(amount) : TimeSpan.FromMinutes(amount));
            return true;
        }
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
    }

    [GeneratedRegex("^-(\\d{1,4})([mh])$")]
    private static partial Regex OffsetPattern();
}
