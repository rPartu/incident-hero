using IncidentHero.Agent.Agents.Analyst;
using IncidentHero.Agent.Agents.Investigator;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Runs;
using IncidentHero.Agent.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace IncidentHero.Agent.Agents;

// Registers what one diagnosis run needs. The caller passes the query tools, because connecting to the
// MCP server is asynchronous and a service registration can't be.
public static class AgentServices
{
    public static IServiceCollection AddIncidentAgent(this IServiceCollection services, IReadOnlyList<QueryTool> queryTools)
    {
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
        services.AddKeyedSingleton(InvestigatorAgent.Name, (provider, _) => InvestigatorAgent.Create(
            provider.GetRequiredService<IChatClient>(),
            Options(provider).Investigator,
            queryTools,
            provider.GetRequiredService<RunRecorder>()));
        services.AddKeyedSingleton(AnalystAgent.Name, (provider, _) => AnalystAgent.Create(
            provider.GetRequiredService<IChatClient>(),
            Options(provider).Analyst));

        services.AddSingleton<DiagnosisRunner>();
        return services;
    }

    private static AgentOptions Options(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<AgentOptions>>().Value;
}
