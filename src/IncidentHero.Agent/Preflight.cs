using OllamaSharp;

namespace IncidentHero.Agent;

// Checks that Grafana answers and that Ollama has the configured model, before a run starts, so a
// missing piece fails in a second with its address instead of halfway through an investigation.
public static class Preflight
{
    public static async Task<string?> CheckAsync(HttpClient grafana, OllamaApiClient ollama, OllamaOptions options, CancellationToken ct)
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
            return $"Couldn't reach Ollama at {options.Endpoint}. Start Ollama first.";
        }

        var wanted = options.Model.Contains(':', StringComparison.Ordinal) ? options.Model : options.Model + ":latest";
        if (!models.Any(model => string.Equals(model.Name, wanted, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Ollama at {options.Endpoint} doesn't have the model {options.Model}. Run: ollama pull {options.Model}";
        }
        return null;
    }
}
