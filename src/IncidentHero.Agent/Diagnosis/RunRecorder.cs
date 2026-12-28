namespace IncidentHero.Agent.Diagnosis;

// What the tools did in one run: every call, its query and the exact text the model got back. The
// tools write it themselves, so the record doesn't depend on the agent framework's internals.
public sealed class RunRecorder
{
    private readonly Lock _gate = new();
    private readonly List<ToolCall> _calls = [];
    private int _issued;

    // Raised after each call, so the console can show the run's progress.
    public event Action<ToolCall>? CallRecorded;

    public IReadOnlyList<ToolCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    // Hands out 1, 2, ... in the order calls start.
    public int NextCallNumber()
    {
        lock (_gate)
        {
            return ++_issued;
        }
    }

    public void Add(ToolCall call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }
        CallRecorded?.Invoke(call);
    }

    public string? OutputOf(string callId) => Calls.FirstOrDefault(call => string.Equals(call.Id, callId, StringComparison.OrdinalIgnoreCase))?.Output;
}
