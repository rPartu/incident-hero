using IncidentHero.Agent.Configuration;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Agents.Analyst;

// The agent that answers: no tools, given everything the investigation saw, it returns the structured
// diagnosis. It is separate because asking for JSON and tools in the same turn can stop a small model
// from calling tools at all: Ollama constrains every token of a turn to the JSON schema.
public static class AnalystAgent
{
    public const string Name = "analyst";

    public static AIAgent Create(IChatClient model, ModelOptions options)
    {
        var chatOptions = ModelSettings.ChatOptions(options);
        // No thinking: it counts towards the output limit, and can use it up before the answer starts.
        chatOptions.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None };

        return new ChatClientAgent(model, new ChatClientAgentOptions
        {
            Name = Name,
            ChatOptions = chatOptions,
            UseProvidedChatClientAsIs = true,
        });
    }
}
