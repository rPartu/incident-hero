using IncidentHero.Agent.Configuration;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Agents;

// The agent that answers: no tools, given everything the investigation saw, it returns the structured
// diagnosis. It is separate because asking for JSON and tools in the same turn can stop a small model
// from calling tools at all: Ollama constrains every token of a turn to the JSON schema.
public static class AnswererAgent
{
    public const string Name = "answerer";

    public static AIAgent Create(IChatClient model, ModelOptions options) =>
        new ChatClientAgent(model, new ChatClientAgentOptions
        {
            Name = Name,
            ChatOptions = ModelSettings.ChatOptions(options),
            UseProvidedChatClientAsIs = true,
        });
}
