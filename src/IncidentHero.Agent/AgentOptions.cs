namespace IncidentHero.Agent;

// The "Agent" section of appsettings.json. Model names live here, never in code. Each agent has its own
// section, so the two can run different models; Ollama and Grafana are shared.
public sealed class AgentOptions
{
    public OllamaOptions Ollama { get; set; } = new();
    public GrafanaOptions Grafana { get; set; } = new();
    public InvestigatorOptions Investigator { get; set; } = new();
    public ModelOptions Answerer { get; set; } = new();

    // Every model the run needs, once each, for the preflight check.
    public IEnumerable<string> Models => new[] { Investigator.Model, Answerer.Model }.Distinct(StringComparer.OrdinalIgnoreCase);
}
