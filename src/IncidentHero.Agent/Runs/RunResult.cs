using IncidentHero.Agent.Diagnosis;

namespace IncidentHero.Agent.Runs;

// What one run gave: a diagnosis, or why there is none and the raw answer.
public sealed record RunResult(
    Diagnosis.Diagnosis? Diagnosis,
    string? Failure,
    string? RawAnswer,
    string Findings,
    IReadOnlyList<InventedEvidence> InventedEvidence,
    TokenUsage InvestigationTokens,
    TokenUsage AnswerTokens,
    TimeSpan Duration)
{
    // The component the model named in a no-fault answer, if it wasn't none. The diagnosis has none.
    public string? ReplacedComponent { get; init; }

    // A run that stopped before the model gave an answer. Its queries are still in the recorder.
    public static RunResult Stopped(string failure, TimeSpan duration) =>
        new(null, failure, null, "", [], new(null, null), new(null, null), duration);
}
