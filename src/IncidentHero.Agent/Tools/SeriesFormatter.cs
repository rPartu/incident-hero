using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Tools;

// Formats a matrix (from PromQL, or from a LogQL metric query) as one row per series: its labels,
// min, max, mean, last, and 12 values spaced evenly across the range. The spaced values show the
// shape (a step, a slow rise, a sawtooth) without listing every point.
public static class SeriesFormatter
{
    public const int MaxSeries = 20;
    public const int SpacedValues = 12;

    public static void Format(JsonElement result, OutputBuilder output)
    {
        var series = result.EnumerateArray()
            .Select(item => new Series(
                Labels(item.GetProperty("metric")),
                [.. item.GetProperty("values").EnumerateArray().Select(point => ParseValue(point[1].GetString()))]))
            .ToList();

        // Labels that are the same on every series are printed once, above the table.
        var keys = series.SelectMany(s => s.Labels.Keys).Distinct().Order(StringComparer.Ordinal).ToList();
        var common = keys
            .Where(key => series.All(s => s.Labels.TryGetValue(key, out var value) && value == series[0].Labels[key]))
            .ToList();
        var columns = keys.Except(common).ToList();

        var points = series.Count > 0 ? series.Max(s => s.Values.Count) : 0;
        output.Line($"   {series.Count} series, up to {points} points each" + (common.Count > 0 ? $", all with {string.Join(", ", common.Select(key => $"{key}={series[0].Labels[key]}"))}" : ""));

        var ordered = series
            .OrderByDescending(s => s.Max)
            .ThenBy(s => string.Join(',', columns.Select(key => s.Labels.GetValueOrDefault(key, ""))), StringComparer.Ordinal)
            .ToList();

        List<string[]> rows = [[.. columns, "min", "max", "mean", "last", "values"]];
        rows.AddRange(ordered.Take(MaxSeries).Select(s => Row(s, columns)));

        var lines = OutputBuilder.Table(rows).ToList();
        output.Line(lines[0]);
        foreach (var line in lines.Skip(1))
        {
            output.Row(line);
        }
        if (ordered.Count > MaxSeries)
        {
            output.Omitted(ordered.Count - MaxSeries, "series (the ones with the smallest max)");
        }
    }

    private static string[] Row(Series series, List<string> columns)
    {
        var cells = columns.Select(key => series.Labels.GetValueOrDefault(key, "-")).ToList();
        cells.AddRange([
            OutputBuilder.Number(series.Min), OutputBuilder.Number(series.Max), OutputBuilder.Number(series.Mean), OutputBuilder.Number(series.Last),
            string.Join(' ', Spaced(series.Values).Select(OutputBuilder.Number)),
        ]);
        return [.. cells];
    }

    private static Dictionary<string, string> Labels(JsonElement metric) =>
        metric.EnumerateObject()
            .Where(label => label.Name != "__name__")
            .ToDictionary(label => label.Name, label => label.Value.GetString() ?? "");

    private static double ParseValue(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private static IEnumerable<double> Spaced(IReadOnlyList<double> values)
    {
        if (values.Count <= SpacedValues)
        {
            return values;
        }
        return Enumerable.Range(0, SpacedValues).Select(i => values[(int)Math.Round(i * (values.Count - 1) / (double)(SpacedValues - 1))]);
    }

    private sealed record Series(Dictionary<string, string> Labels, IReadOnlyList<double> Values)
    {
        private IEnumerable<double> Numbers => Values.Where(double.IsFinite);
        public double Min => Numbers.DefaultIfEmpty(double.NaN).Min();
        public double Max => Numbers.DefaultIfEmpty(double.NaN).Max();
        public double Mean => Numbers.DefaultIfEmpty(double.NaN).Average();
        public double Last => Values.Count > 0 ? Values[^1] : double.NaN;
    }
}
