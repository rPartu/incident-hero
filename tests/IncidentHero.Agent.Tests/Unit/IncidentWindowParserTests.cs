using IncidentHero.Agent.Incident;

namespace IncidentHero.Agent.Tests.Unit;

public sealed class IncidentWindowParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Diagnose_alone_uses_the_last_10_minutes()
    {
        var window = IncidentWindowParser.Parse(["diagnose"], Now, out _);

        Assert.Equal(new IncidentWindow(Now.AddMinutes(-10), Now), window);
        Assert.Equal(Now.AddMinutes(-20), window!.BaselineStart);
    }

    [Fact]
    public void Window_sets_the_length()
    {
        var window = IncidentWindowParser.Parse(["diagnose", "--window", "15m"], Now, out _);

        Assert.Equal(TimeSpan.FromMinutes(15), window!.Length);
    }

    [Fact]
    public void From_and_to_set_a_fixed_range()
    {
        var window = IncidentWindowParser.Parse(["diagnose", "--from", "2026-12-28T10:00:00Z", "--to", "2026-12-28T10:10:00Z"], Now, out _);

        Assert.Equal(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero), window!.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 9, 50, 0, TimeSpan.Zero), window.BaselineStart);
    }

    [Theory]
    [InlineData("diagnose", "--window", "ten")]
    [InlineData("diagnose", "--window", "0m")]
    [InlineData("diagnose", "--from", "2026-12-28T10:10:00Z", "--to", "2026-12-28T10:00:00Z")]
    [InlineData("investigate")]
    public void Bad_arguments_give_an_error(params string[] args)
    {
        Assert.Null(IncidentWindowParser.Parse(args, Now, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}
