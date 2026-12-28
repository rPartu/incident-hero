using System.Globalization;

namespace IncidentHero.Agent.Tools.Formatting;

// How single values are written in every tool result.
public static class ValueText
{
    private static readonly char[] LineBreaks = ['\n', '\r', '\t'];

    // Three significant figures, never an exponent: 191400, 276, 19.6, 1.23, 0.00484.
    public static string Number(double value)
    {
        if (!double.IsFinite(value))
        {
            return "-";
        }
        var size = Math.Abs(value);
        var decimals = size switch
        {
            0 or >= 100 => 0,
            >= 10 => 1,
            >= 1 => 2,
            _ => Math.Min(6, 2 - (int)Math.Floor(Math.Log10(size))),
        };
        return Math.Round(value, decimals).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
    }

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
