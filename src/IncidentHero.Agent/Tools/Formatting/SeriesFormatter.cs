using IncidentHero.Agent.Telemetry.Results;

namespace IncidentHero.Agent.Tools.Formatting;

// Writes series as a table with one row each: its labels, min, max, mean, last, and 12 values spaced
// evenly over the range. The spaced values show the shape (a step, a slow rise, a sawtooth) without
// listing every point. Labels that are the same on every series are written once, above the table:
//
//   3 series, up to 41 points each, all with service_name=ledger-api
//   http_route  min  max  mean  last  values
//   /entries    10   20   16.5  20    10 19.5 20
public static class SeriesFormatter
{
    private const int MaxSeries = 20;
    private const int SpacedValues = 12;

    public static void Format(List<MetricSeries> series, OutputBuilder output)
    {
        if (series.Count == 0)
        {
            return;
        }
        var labels = series.SelectMany(s => s.Labels.Keys).Distinct().Order(StringComparer.Ordinal).ToList();
        var sharedLabels = labels.Where(label => IsShared(label, series)).ToList();
        var columns = labels.Except(sharedLabels).ToList();

        output.Line(Summary(series, sharedLabels));

        var largestFirst = series
            .OrderByDescending(s => s.Max)
            .ThenBy(s => string.Join(',', columns.Select(label => s.Labels.GetValueOrDefault(label, ""))), StringComparer.Ordinal);

        List<string[]> rows = [[.. columns, "min", "max", "mean", "last", "values"]];
        rows.AddRange(largestFirst.Take(MaxSeries).Select(s => Row(s, columns)));

        var table = TextTable.Align(rows);
        output.Line(table[0]);
        foreach (var row in table.Skip(1))
        {
            output.Row(row);
        }
        if (series.Count > MaxSeries)
        {
            output.Note($"{series.Count - MaxSeries} more series (the ones with the smallest max) not shown.");
        }
    }

    private static bool IsShared(string label, List<MetricSeries> series)
    {
        var first = series[0].Labels.GetValueOrDefault(label);
        return first is not null && series.All(s => s.Labels.GetValueOrDefault(label) == first);
    }

    private static string Summary(List<MetricSeries> series, List<string> sharedLabels)
    {
        var summary = $"   {series.Count} series, up to {series.Max(s => s.Values.Count)} points each";
        return sharedLabels.Count == 0
            ? summary
            : $"{summary}, all with {string.Join(", ", sharedLabels.Select(label => $"{label}={series[0].Labels[label]}"))}";
    }

    private static string[] Row(MetricSeries series, List<string> columns) =>
    [
        .. columns.Select(label => series.Labels.GetValueOrDefault(label, "-")),
        ValueText.Number(series.Min),
        ValueText.Number(series.Max),
        ValueText.Number(series.Mean),
        ValueText.Number(series.Last),
        string.Join(' ', Spaced(series.Values).Select(ValueText.Number)),
    ];

    // Always includes the first and the last value.
    private static IEnumerable<double> Spaced(List<double> values)
    {
        if (values.Count <= SpacedValues)
        {
            return values;
        }
        var gap = (values.Count - 1) / (SpacedValues - 1.0);
        return Enumerable.Range(0, SpacedValues).Select(i => values[(int)Math.Round(i * gap)]);
    }
}
