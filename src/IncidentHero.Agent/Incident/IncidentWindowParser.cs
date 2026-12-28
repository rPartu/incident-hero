using System.Globalization;

namespace IncidentHero.Agent.Incident;

// Works out the incident window from the arguments: diagnose [--window <n>m | --from <time> --to <time>].
// The arguments are a command, not configuration, so they are read here rather than passed to the host.
public static class IncidentWindowParser
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);

    public const string Usage = """
        Usage:
          diagnose                              investigate the last 10 minutes
          diagnose --window <minutes>m          investigate the last <minutes> minutes, e.g. --window 15m
          diagnose --from <time> --to <time>    investigate a fixed range, e.g. --from 2026-12-28T10:00:00Z --to 2026-12-28T10:10:00Z
        """;

    // Returns the window, or null with an error message when the arguments can't be used.
    public static IncidentWindow? Parse(string[] args, DateTimeOffset now, out string? error)
    {
        error = null;
        switch (args)
        {
            case ["diagnose"]:
                return IncidentWindow.Ending(now, DefaultWindow);
            case ["diagnose", "--window", var window]:
                if (TryParseMinutes(window, out var length))
                {
                    return IncidentWindow.Ending(now, length);
                }
                error = $"--window takes a number of minutes such as 10m, not '{window}'.";
                return null;
            case ["diagnose", "--from", var from, "--to", var to]:
                if (!TryParseTime(from, out var start) || !TryParseTime(to, out var end))
                {
                    error = "--from and --to take ISO times such as 2026-12-28T10:00:00Z.";
                    return null;
                }
                if (start >= end)
                {
                    error = "--from must be before --to.";
                    return null;
                }
                return new IncidentWindow(start, end);
            default:
                error = "Unknown command.";
                return null;
        }
    }

    private static bool TryParseMinutes(string text, out TimeSpan length)
    {
        length = default;
        if (!text.EndsWith('m') || !int.TryParse(text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 1 or > 120)
        {
            return false;
        }
        length = TimeSpan.FromMinutes(minutes);
        return true;
    }

    private static bool TryParseTime(string text, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
}
