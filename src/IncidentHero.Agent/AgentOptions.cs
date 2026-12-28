namespace IncidentHero.Agent;

// The "Agent" section of appsettings.json. Model names live here, never in code.
public sealed class AgentOptions
{
    public OllamaOptions Ollama { get; set; } = new();
    public GrafanaOptions Grafana { get; set; } = new();

    // How many queries the agent may send in one investigation, rejected ones included.
    public int MaxToolCalls { get; set; } = 15;
}

public sealed class OllamaOptions
{
    public Uri Endpoint { get; set; } = new("http://localhost:11434");
    public string Model { get; set; } = "";

    // Sent as Ollama's num_ctx on every request. Ollama's default is far shorter than a run, and it
    // drops the oldest messages without saying so when a conversation outgrows it.
    public int ContextLength { get; set; } = 32768;
}

public sealed class GrafanaOptions
{
    public Uri BaseAddress { get; set; } = new("http://localhost:3000");
}
