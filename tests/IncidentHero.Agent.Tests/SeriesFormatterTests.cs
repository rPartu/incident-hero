using System.Text.Json;
using IncidentHero.Agent.Telemetry.Results;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class SeriesFormatterTests
{
    private static string Format(JsonElement result)
    {
        var output = new OutputBuilder("Q1");
        SeriesFormatter.Format(MetricSeries.ReadAll(result), output);
        return output.ToString();
    }

    private static string Squeeze(string text) => System.Text.RegularExpressions.Regex.Replace(text, " +", " ");

    [Fact]
    public void Each_series_is_one_row_with_its_labels_and_statistics()
    {
        var text = Format(Fixture.Json("prom-range.json").GetProperty("data").GetProperty("result"));

        Assert.Contains("3 series", text, StringComparison.Ordinal);
        Assert.Contains("http_response_status_code  http_route", text, StringComparison.Ordinal);
        Assert.Contains("min", text, StringComparison.Ordinal);
        var settle = text.Split('\n').Single(line => line.StartsWith("200 ", StringComparison.Ordinal));
        Assert.Contains("/entries/{entryId:guid}/settle  ledger-api", settle, StringComparison.Ordinal);
        Assert.Contains("10.02976 20 16.67659 20 10.02976 20 20", Squeeze(settle), StringComparison.Ordinal);
    }

    [Fact]
    public void Labels_shared_by_every_series_are_printed_once()
    {
        var text = Format(Fixture.Json("loki-metric.json").GetProperty("data").GetProperty("result"));

        Assert.Contains("all with detected_level=info", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Many_points_are_shown_as_12_spaced_values()
    {
        var points = Enumerable.Range(0, 60).Select(i => new object[] { 1_798_461_000 + i * 15, (i < 30 ? 0 : 270).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var result = Fixture.Parse(JsonSerializer.Serialize(new[] { new { metric = new Dictionary<string, string> { ["route"] = "/settle" }, values = points } }));

        var row = Format(result).Split('\n').Last();

        Assert.EndsWith("0 0 0 0 0 0 270 270 270 270 270 270", row, StringComparison.Ordinal);
    }

    [Fact]
    public void Series_past_20_are_left_out_smallest_first_and_counted()
    {
        var series = Enumerable.Range(1, 25).Select(i => new { metric = new Dictionary<string, string> { ["queue"] = $"q{i:00}" }, values = new[] { new object[] { 1, i.ToString(System.Globalization.CultureInfo.InvariantCulture) } } });

        var text = Format(Fixture.Parse(JsonSerializer.Serialize(series)));

        Assert.Contains("q25", text, StringComparison.Ordinal);
        Assert.DoesNotContain("q05", text, StringComparison.Ordinal);
        Assert.Contains("5 more series", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_values_print_as_a_dash()
    {
        var result = Fixture.Parse("""[{"metric":{"service_name":"ledger-api"},"values":[[1,"NaN"],[2,"NaN"]]}]""");

        Assert.EndsWith("- - - - - -", Squeeze(Format(result)), StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_response_gives_the_same_text()
    {
        var result = Fixture.Json("prom-range.json").GetProperty("data").GetProperty("result");

        Assert.Equal(Format(result), Format(result));
    }
}
