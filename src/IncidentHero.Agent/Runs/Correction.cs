using IncidentHero.Agent.Diagnosis;

namespace IncidentHero.Agent.Runs;

// The one correction a run asks for when its evidence was flagged: the evidence as first given, what is
// still flagged in the evidence that was saved, and why the correction wasn't used, if it wasn't.
public sealed record Correction(
    IReadOnlyList<Evidence> FirstEvidence,
    IReadOnlyList<InventedEvidence> StillInvented,
    string? Failure,
    TokenUsage Tokens);
