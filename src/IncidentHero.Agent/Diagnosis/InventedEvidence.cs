namespace IncidentHero.Agent.Diagnosis;

// Evidence whose call or quote doesn't exist in the run, and which of the two it is. FoundIn is the call
// that does have the quote, when the model only cited the wrong one.
public sealed record InventedEvidence(string CallId, string Quote, string Reason, string? FoundIn);
