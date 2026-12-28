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

public sealed class OllamaOptions
{
    public Uri Endpoint { get; set; } = new("http://localhost:11434");
}

public sealed class GrafanaOptions
{
    public Uri BaseAddress { get; set; } = new("http://localhost:3000");
}

// The model one agent runs on.
public class ModelOptions
{
    public string Model { get; set; } = "";

    // Sent as Ollama's num_ctx on every request. Ollama's default is far shorter than a run, and it
    // drops the oldest messages without saying so when a conversation outgrows it.
    public int ContextLength { get; set; } = 32768;
}

public sealed class InvestigatorOptions : ModelOptions
{
    // How many queries the agent may send in one investigation, rejected ones included.
    public int MaxToolCalls { get; set; } = 15;
}
