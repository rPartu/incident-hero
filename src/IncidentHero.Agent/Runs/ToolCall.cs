using System.Text.Json;

namespace IncidentHero.Agent.Runs;

// Arguments is what the tool was called with, our defaults included, and Output the exact text the model got back.
// Outcome is one of: ok, error, limit.
public sealed record ToolCall(string Id, string Tool, JsonElement Arguments, string Outcome, string Output, long DurationMs);
