namespace IncidentHero.Agent.Diagnosis;

// Outcome is one of: ok, no-data, query-error, timeout, range-error, backend-error, limit.
public sealed record ToolCall(string Id, string Tool, string Query, string? Range, string Outcome, string Output, long DurationMs);
