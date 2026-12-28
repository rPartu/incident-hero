namespace IncidentHero.Agent;

// The model one agent runs on.
public class ModelOptions
{
    public string Model { get; set; } = "";

    // Sent as Ollama's num_ctx on every request. Ollama's default is far shorter than a run, and it
    // drops the oldest messages without saying so when a conversation outgrows it.
    public int ContextLength { get; set; } = 32768;
}
