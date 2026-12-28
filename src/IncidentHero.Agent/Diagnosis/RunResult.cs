namespace IncidentHero.Agent.Diagnosis;

// What one run gave: a diagnosis, or why there is none and the raw answer.
public sealed record RunResult(
    Diagnosis? Diagnosis,
    string? Failure,
    string? RawAnswer,
    string Findings,
    IReadOnlyList<InventedEvidence> InventedEvidence,
    TokenUsage InvestigationTokens,
    TokenUsage AnswerTokens,
    TimeSpan Duration);
