using System.Globalization;

namespace IncidentHero.Agent.Tools.Formatting;

// How single values are written in every tool result.
public static class ValueText
{
    private static readonly char[] LineBreaks = ['\n', '\r', '\t'];

    // Backends return up to 17 digits, such as 0.004840241796200345. The model needs five decimals at
    // most: enough for a latency in seconds, and short enough to compare 12 values in a row.
    public static string Number(double value) =>
        double.IsFinite(value) ? value.ToString("0.#####", CultureInfo.InvariantCulture) : "-";

    public static string Milliseconds(double ms) =>
        ms.ToString(ms < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms";

    public static string Time(DateTimeOffset time) =>
        time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    // Puts a value on one line and shortens it: SQL and stack traces are long and carry newlines.
    public static string Short(string value, int length)
    {
        var parts = value.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var oneLine = string.Join(' ', parts);
        return oneLine.Length <= length ? oneLine : oneLine[..length] + "...";
    }
}
