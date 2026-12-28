namespace IncidentHero.Agent.Telemetry.Results;

// Something recorded during a span, such as an exception.
public sealed record SpanEvent(string Name, Dictionary<string, string> Attributes);
