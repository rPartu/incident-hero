using OllamaSharp;

namespace IncidentHero.Agent;

// Checks that Grafana answers and that Ollama has every configured model, before a run starts, so a
// missing piece fails in a second with its address instead of halfway through an investigation.
public static class Preflight
{
    public static async Task<string?> CheckAsync(HttpClient grafana, OllamaApiClient ollama, AgentOptions options, CancellationToken ct)
    {
        try
        {
            using var health = await grafana.GetAsync("/api/health", ct);
            if (!health.IsSuccessStatusCode)
            {
                return $"Grafana at {grafana.BaseAddress} answered {(int)health.StatusCode}. Is the lab running?";
            }
        }
        catch (HttpRequestException)
        {
            return $"Couldn't reach Grafana at {grafana.BaseAddress}. Start the lab first (see the README).";
        }

        IEnumerable<OllamaSharp.Models.Model> models;
        try
        {
            models = await ollama.ListLocalModelsAsync(ct);
        }
        catch (HttpRequestException)
        {
            return $"Couldn't reach Ollama at {options.Ollama.Endpoint}. Start Ollama first.";
        }

        foreach (var model in options.Models)
        {
            var wanted = model.Contains(':', StringComparison.Ordinal) ? model : model + ":latest";
            if (!models.Any(local => string.Equals(local.Name, wanted, StringComparison.OrdinalIgnoreCase)))
            {
                return $"Ollama at {options.Ollama.Endpoint} doesn't have the model {model}. Run: ollama pull {model}";
            }
        }
        return null;
    }
}
