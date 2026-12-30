using IncidentHero.Agent.Agents.Investigator.Tools;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Runs;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Agents.Investigator;

// The agent that investigates: it has the query tools and calls them until it can say which
// component is at fault and why. Its findings are plain text; the analyst turns them into a diagnosis.
public static class InvestigatorAgent
{
    public const string Name = "investigator";

    public static AIAgent Create(IChatClient model, InvestigatorOptions options, IReadOnlyList<GrafanaTool> grafanaTools, RunRecorder recorder)
    {
        var chatOptions = ModelSettings.ChatOptions(options);
        chatOptions.Tools = [.. grafanaTools.Select(tool => new InvestigatorTool(tool, recorder, options.MaxToolCalls))];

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
