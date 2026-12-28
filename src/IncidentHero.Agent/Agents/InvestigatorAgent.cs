using IncidentHero.Agent.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Agents;

// The agent that investigates: it has the three query tools and calls them until it can say which
// component is at fault and why. Its findings are plain text; the answerer turns them into a diagnosis.
public static class InvestigatorAgent
{
    public const string Name = "investigator";

    public static AIAgent Create(IChatClient model, InvestigatorOptions options, TelemetryTools tools)
    {
        var chatOptions = ModelSettings.ChatOptions(options);
        chatOptions.Tools =
        [
            AIFunctionFactory.Create(tools.QueryLogs, "query_logs"),
            AIFunctionFactory.Create(tools.QueryMetrics, "query_metrics"),
            AIFunctionFactory.Create(tools.QueryTraces, "query_traces"),
        ];

        // The function-invoking client runs the tool calls the model asks for and sends the results
        // back. Built here, rather than left to the agent's defaults, to bound the loop: the tools
        // refuse past MaxToolCalls, and this stops a model that keeps calling anyway.
        var withTools = model.AsBuilder()
            .UseFunctionInvocation(configure: client => client.MaximumIterationsPerRequest = options.MaxToolCalls + 2)
            .Build();

        return new ChatClientAgent(withTools, new ChatClientAgentOptions
        {
            Name = Name,
            ChatOptions = chatOptions,
            UseProvidedChatClientAsIs = true,
        });
    }
}
