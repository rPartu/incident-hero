namespace IncidentHero.Agent.Telemetry;

public sealed record BackendResponse(Backend Backend, QueryOutcome Outcome, string Body);
