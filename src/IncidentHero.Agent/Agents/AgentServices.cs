using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace IncidentHero.Agent.Agents;

// Registers what one diagnosis run needs. The incident window is registered by the caller, since it
// comes from the command line.
public static class AgentServices
{
    public static IServiceCollection AddIncidentAgent(this IServiceCollection services)
    {
        services.AddHttpClient<GrafanaClient>((provider, http) =>
        {
            http.BaseAddress = Options(provider).Grafana.BaseAddress;
            // Each query has its own 30 s limit (GrafanaClient.QueryTimeout); this is only a backstop.
            http.Timeout = TimeSpan.FromMinutes(1);
        });

        // One Ollama client for both agents; each agent names its own model on every request.
        // An answer comes back whole, not streamed, and a small GPU can take minutes over one, so the
        // usual 100-second limit is too short. MaxOutputTokens keeps a working model well inside this one, so
        // reaching it means that Ollama has stalled.
        services.AddSingleton<IChatClient>(provider => new OllamaApiClient(new HttpClient
        {
            BaseAddress = Options(provider).Ollama.Endpoint,
            Timeout = TimeSpan.FromMinutes(5),
        }));

        services.AddSingleton<RunRecorder>();
        services.AddSingleton(provider => new TelemetryTools(
            provider.GetRequiredService<GrafanaClient>(),
            provider.GetRequiredService<IncidentWindow>(),
            provider.GetRequiredService<RunRecorder>(),
            Options(provider).Investigator.MaxToolCalls));

        services.AddKeyedSingleton(InvestigatorAgent.Name, (provider, _) => InvestigatorAgent.Create(
            provider.GetRequiredService<IChatClient>(),
            Options(provider).Investigator,
            provider.GetRequiredService<TelemetryTools>()));
        services.AddKeyedSingleton(AnswererAgent.Name, (provider, _) => AnswererAgent.Create(
            provider.GetRequiredService<IChatClient>(),
            Options(provider).Answerer));

        services.AddSingleton<DiagnosisRunner>();
        return services;
    }

    private static AgentOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<AgentOptions>>().Value;
}
