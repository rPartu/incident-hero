using IncidentHero.Agent.Telemetry;

namespace IncidentHero.Agent.Tests;

public sealed class QueryRangeParserTests
{
    private static readonly IncidentWindow Window = new(Synthetic.Start, Synthetic.Start.AddMinutes(10));

    [Fact]
    public void No_start_or_end_means_the_incident_window()
    {
        Assert.Equal(new QueryRange(Window.Start, Window.End), QueryRangeParser.Parse(null, null, Window, out _));
    }

    [Fact]
    public void Offsets_count_back_from_the_end_of_the_window()
    {
        var range = QueryRangeParser.Parse("-20m", "-10m", Window, out _);

        Assert.Equal(new QueryRange(Window.BaselineStart, Window.Start), range);
    }

    [Fact]
    public void An_end_alone_keeps_the_window_length()
    {
        var range = QueryRangeParser.Parse(null, "-10m", Window, out _);

        Assert.Equal(new QueryRange(Window.BaselineStart, Window.Start), range);
    }

    [Theory]
    [InlineData("-3h", null)]
    [InlineData("-5m", "-10m")]
    [InlineData("yesterday", null)]
    public void Unusable_ranges_give_an_error(string? start, string? end)
    {
        Assert.Null(QueryRangeParser.Parse(start, end, Window, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}
