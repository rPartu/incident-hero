using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// One series over time, from PromQL or from a LogQL metric query. A point without a value is NaN.
public sealed record MetricSeries(Dictionary<string, string> Labels, List<double> Values)
{
    public double Min => Numbers.Min();
    public double Max => Numbers.Max();
    public double Mean => Numbers.Average();
    public double Last => Values.LastOrDefault(double.NaN);

    // The points that have a value, or a single NaN when none does.
    private IEnumerable<double> Numbers => Values.Where(double.IsFinite).DefaultIfEmpty(double.NaN);

    // Reads the "result" of a range query, which both backends return in Prometheus's format.
    public static List<MetricSeries> ReadAll(JsonElement matrix) =>
        [.. matrix.EnumerateArray().Select(series => new MetricSeries(
            ReadLabels(series.GetProperty("metric")),
            [.. series.GetProperty("values").EnumerateArray().Select(ReadValue)]))];

    private static Dictionary<string, string> ReadLabels(JsonElement metric) =>
        metric.EnumerateObject()
            .Where(label => label.Name != "__name__")
            .ToDictionary(label => label.Name, label => label.Value.GetString() ?? "");

    // Each point is a pair: the time, then the value as text.
    private static double ReadValue(JsonElement point) =>
        double.TryParse(point[1].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
}
