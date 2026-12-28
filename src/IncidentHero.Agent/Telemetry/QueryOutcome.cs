namespace IncidentHero.Agent.Telemetry;

public enum QueryOutcome
{
    Ok,
    // The backend refused the query: a syntax error, an unknown function. Body holds its message.
    Rejected,
    // Only for a trace ID that Tempo doesn't have.
    NotFound,
    Timeout,
    // Grafana or the backend failed for a reason that isn't the query. Body says what happened.
    BackendError,
}
