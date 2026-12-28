using IncidentHero.Agent.Telemetry;

namespace IncidentHero.Agent.Tests;

public sealed class QueryRangeTests
{
    private static readonly IncidentWindow Window = new(Synthetic.Start, Synthetic.Start.AddMinutes(10));

    [Fact]
    public void No_start_or_end_means_the_incident_window()
    {
        Assert.Equal(new QueryRange(Window.Start, Window.End), QueryRange.Resolve(null, null, Window, out _));
    }

    [Fact]
    public void Offsets_count_back_from_the_end_of_the_window()
    {
        var range = QueryRange.Resolve("-20m", "-10m", Window, out _);

        Assert.Equal(new QueryRange(Window.BaselineStart, Window.Start), range);
    }

    [Fact]
    public void An_end_alone_keeps_the_window_length()
    {
        var range = QueryRange.Resolve(null, "-10m", Window, out _);

        Assert.Equal(new QueryRange(Window.BaselineStart, Window.Start), range);
    }

    [Theory]
    [InlineData("-3h", null)]
    [InlineData("-5m", "-10m")]
    [InlineData("yesterday", null)]
    public void Unusable_ranges_give_an_error(string? start, string? end)
    {
        Assert.Null(QueryRange.Resolve(start, end, Window, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void The_step_gives_about_60_points_and_never_less_than_15_s()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), new QueryRange(Window.Start, Window.End).Step);
        Assert.Equal(TimeSpan.FromSeconds(60), new QueryRange(Window.Start, Window.Start.AddHours(1)).Step);
    }
}
