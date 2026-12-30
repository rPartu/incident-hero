namespace IncidentHero.Agent.Diagnosis;

// Evidence whose call or quote doesn't exist in the run, and which of the two it is.
public sealed record InventedEvidence(string CallId, string Quote, string Reason);
