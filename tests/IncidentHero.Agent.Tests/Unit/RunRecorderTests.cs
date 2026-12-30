using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Tests.Unit;

public sealed class RunRecorderTests
{
    [Fact]
    public void Each_call_is_announced_as_it_is_recorded()
    {
        var recorder = new RunRecorder();
        var announced = new List<ToolCall>();
        recorder.CallRecorded += announced.Add;
        var call = new ToolCall("Q1", "query_prometheus", default, "ok", "Q1 metrics  up", 5);

        recorder.Add(call);

        Assert.Equal([call], announced);
        Assert.Equal([call], recorder.Calls);
    }
}
