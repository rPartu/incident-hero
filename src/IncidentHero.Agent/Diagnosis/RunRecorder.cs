namespace IncidentHero.Agent.Diagnosis;

// What the tools did in one run: every call, its query and the exact text the model got back. The
// tools write it themselves, so the record doesn't depend on the agent framework's internals.
public sealed class RunRecorder
{
    private readonly Lock _gate = new();
    private readonly List<ToolCall> _calls = [];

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

    private int _issued;

    // Hands out Q1, Q2, ... in the order _calls start.
    public string NextCallId()
    {
        lock (_gate)
        {
            return $"Q{++_issued}";
        }
    }

    public void Add(ToolCall call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }
    }

    public string? OutputOf(string callId) => Calls.FirstOrDefault(call => string.Equals(call.Id, callId, StringComparison.OrdinalIgnoreCase))?.Output;
}

// Outcome is one of: ok, no-data, query-error, timeout, range-error, backend-error, limit.
public sealed record ToolCall(string Id, string Tool, string Query, string? Range, string Outcome, string Output, long DurationMs);
