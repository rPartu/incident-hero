namespace IncidentHero.Agent.Diagnosis;

// What the model is asked for when some of its evidence was flagged. It has only the evidence, so a
// correction can't change the diagnosis itself.
public sealed record EvidenceCorrection(IReadOnlyList<Evidence> Evidence);
