using IncidentHero.Agent.Diagnosis;

namespace IncidentHero.Agent.Tests;

public sealed class RunRecorderTests
{
    [Fact]
    public void Each_call_is_announced_as_it_is_recorded()
    {
        var recorder = new RunRecorder();
        var announced = new List<ToolCall>();
        recorder.CallRecorded += announced.Add;
        var call = new ToolCall("Q1", "query_metrics", "up", "10:00:00 to 10:10:00", "ok", "Q1 metrics  up", 5);

        recorder.Add(call);

        Assert.Equal([call], announced);
        Assert.Equal([call], recorder.Calls);
    }
}
