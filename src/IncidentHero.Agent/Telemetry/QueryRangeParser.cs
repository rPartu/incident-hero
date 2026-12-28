using System.Globalization;
using System.Text.RegularExpressions;

namespace IncidentHero.Agent.Telemetry;

// Reads the start and end the model gives with one query: ISO times, or offsets from the end of the
// incident window ("-20m", "-1h"). Leaving both out means the incident window. The window itself
// comes from the person running the agent, and IncidentWindowParser reads it.
public static partial class QueryRangeParser
{
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(2);

    // Returns null and an error message when the range can't be used.
    public static QueryRange? Parse(string? start, string? end, IncidentWindow window, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(start) && string.IsNullOrWhiteSpace(end))
        {
            return new QueryRange(window.Start, window.End);
        }
        if (!TryParse(end, window.End, window, out var to) || !TryParse(start, to - window.Length, window, out var from))
        {
            error = "start and end take an ISO time such as 2026-12-28T10:00:00Z, or an offset from the end of the incident window such as -20m or -1h.";
            return null;
        }
        if (from >= to)
        {
            error = $"start ({QueryRange.Time(from)}) must be before end ({QueryRange.Time(to)}).";
            return null;
        }
        if (to - from > MaxLength)
        {
            error = $"the range is {(to - from).TotalMinutes:0} minutes; at most {MaxLength.TotalMinutes:0} minutes are allowed in one query.";
            return null;
        }
        return new QueryRange(from, to);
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
