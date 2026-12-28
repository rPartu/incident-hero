using IncidentHero.Agent.Configuration;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;

namespace IncidentHero.Agent.Agents;

// The per-request settings for an agent's model: which model, how much it may write in one
// turn, and Ollama's context length.
internal static class ModelSettings
{
    public static ChatOptions ChatOptions(ModelOptions options)
    {
        var chatOptions = new ChatOptions { ModelId = options.Model, MaxOutputTokens = options.MaxOutputTokens };
        chatOptions.AddOllamaOption(OllamaOption.NumCtx, options.ContextLength);
        return chatOptions;
    }
}
