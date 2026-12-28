using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// One span that matched a search. Name is empty when Tempo leaves it out.
public sealed record FoundSpan(string Service, string Name, double DurationMs, Dictionary<string, string> Attributes)
{
    public static FoundSpan Read(JsonElement span)
    {
        var attributes = TempoJson.Attributes(span);
        attributes.Remove("service.name", out var service);
        return new FoundSpan(service ?? "?", TempoJson.Text(span, "name"), TempoJson.Number(span, "durationNanos") / 1e6, attributes);
    }
}
