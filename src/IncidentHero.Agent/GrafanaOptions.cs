namespace IncidentHero.Agent;

public sealed class GrafanaOptions
{
    public Uri BaseAddress { get; set; } = new("http://localhost:3000");
}
