namespace IncidentHero.Agent.Configuration;

public sealed class OllamaOptions
{
    public Uri Endpoint { get; set; } = new("http://localhost:11434");
}
