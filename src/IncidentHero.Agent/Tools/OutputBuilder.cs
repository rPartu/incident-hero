using System.Globalization;
using System.Text;

namespace IncidentHero.Agent.Tools;

// Builds one tool result: the header lines, then rows in order until the next one would pass the size
// cap, then one line saying how many rows were cut. About 6,000 characters is 1,500 tokens.
public sealed class OutputBuilder(int cap = OutputBuilder.DefaultCap)
{
    public const int DefaultCap = 6000;

    // Room kept for the closing "cut" line.
    private const int Reserve = 100;

    private readonly StringBuilder _text = new();
    private int _cutRows;

    // Header lines always go in.
    public OutputBuilder Line(string line)
    {
        _text.Append(line).Append('\n');
        return this;
    }

    // A row is a line or a short block of lines that belongs together. Once one row doesn't fit,
    // every later row is cut too, so what is shown is always the start of the ordered list.
    public void Row(string row)
    {
        if (_cutRows == 0 && _text.Length + row.Length + 1 <= cap - Reserve)
        {
            _text.Append(row).Append('\n');
        }
        else
        {
            _cutRows++;
        }
    }

    // Counts rows left out before they were offered, such as series past the series limit.
    public void Omitted(int rows, string what) => _omitted.Add($"{rows} more {what} not shown.");

    private readonly List<string> _omitted = [];

    public override string ToString()
    {
        var result = new StringBuilder(_text.ToString());
        foreach (var line in _omitted)
        {
            result.Append(line).Append('\n');
        }
        if (_cutRows > 0)
        {
            result.Append(CultureInfo.InvariantCulture, $"... {_cutRows} more rows cut to stay under the {cap:N0}-character limit; narrow the query to see them.\n");
        }
        return result.ToString().TrimEnd('\n');
    }

    // Numbers keep 3 significant figures, and never use exponents.
    public static string Number(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "-";
        }
        var magnitude = Math.Abs(value);
        if (magnitude >= 100 || value == Math.Round(value))
        {
            return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        }
        var decimals = magnitude >= 10 ? 1 : magnitude >= 1 ? 2 : Math.Min(6, 2 - (int)Math.Floor(Math.Log10(magnitude)));
        return Math.Round(value, decimals).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
    }

    public static string Milliseconds(double ms) => ms < 10 ? $"{ms.ToString("0.0", CultureInfo.InvariantCulture)} ms" : $"{Math.Round(ms).ToString("0", CultureInfo.InvariantCulture)} ms";

    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    // Shortens a value and puts it on one line: SQL and stack traces carry newlines.
    public static string Cut(string value, int length)
    {
        var flat = string.Join(' ', value.Split((char[])['\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return flat.Length <= length ? flat : flat[..length] + "...";
    }

    // Pads columns so a table reads as one. Every row must have the same number of cells.
    public static IEnumerable<string> Table(IReadOnlyList<string[]> rows)
    {
        if (rows.Count == 0)
        {
            yield break;
        }
        var widths = Enumerable.Range(0, rows[0].Length).Select(column => rows.Max(row => row[column].Length)).ToArray();
        foreach (var row in rows)
        {
            yield return string.Join("  ", row.Select((cell, column) => column == row.Length - 1 ? cell : cell.PadRight(widths[column]))).TrimEnd();
        }
    }
}
