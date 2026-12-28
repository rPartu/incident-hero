using IncidentHero.Agent.Telemetry;

namespace IncidentHero.Agent.Tests;

public sealed class QueryRangeTests
{
    [Fact]
    public void The_step_gives_about_60_points_and_never_less_than_15_s()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), new QueryRange(Synthetic.Start, Synthetic.Start.AddMinutes(10)).Step);
        Assert.Equal(TimeSpan.FromSeconds(60), new QueryRange(Synthetic.Start, Synthetic.Start.AddHours(1)).Step);
    }
}
