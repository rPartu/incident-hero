using IncidentHero.Agent.Diagnosis;

namespace IncidentHero.Agent.Runs;

// What one run gave: a diagnosis, or why there is none and the raw answer. InventedEvidence is what was
// flagged in the evidence as first given, which is what counts for grading: a correction could swap a
// made-up quote for a real one that doesn't support the claim.
public sealed record RunResult(
    Diagnosis.Diagnosis? Diagnosis,
    string? Failure,
    string? RawAnswer,
    string Findings,
    IReadOnlyList<InventedEvidence> InventedEvidence,
    Correction? Correction,
    TokenUsage InvestigationTokens,
    TokenUsage AnswerTokens,
    TimeSpan Duration)
{
    // The component the model named in a no-fault answer, if it wasn't none. The diagnosis has none.
    public string? ReplacedComponent { get; init; }

    // A run that stopped before the model gave an answer. Its queries are still in the recorder.
    public static RunResult Stopped(string failure, TimeSpan duration) =>
        new(null, failure, null, "", [], null, new(null, null), new(null, null), duration);
}
