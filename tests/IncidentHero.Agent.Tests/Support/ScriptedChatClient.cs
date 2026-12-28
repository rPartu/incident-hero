using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests.Support;

// A stand-in for the model: answers each request with the _next scripted response, and keeps what it
// was asked, so the agent loop can be tested without Ollama.
public sealed class ScriptedChatClient(params Func<IReadOnlyList<ChatMessage>, ChatOptions?, ChatResponse>[] script) : IChatClient
{
    private int _next;

    public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = [];

    public static Func<IReadOnlyList<ChatMessage>, ChatOptions?, ChatResponse> ToolCall(string tool, Dictionary<string, object?> arguments) =>
        (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent($"call-{tool}", tool, arguments)]))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 },
        };

    public static Func<IReadOnlyList<ChatMessage>, ChatOptions?, ChatResponse> Text(string text) =>
        (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = 200, OutputTokenCount = 20 } };

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Requests.Add((list, options));
        return Task.FromResult(script[_next++](list, options));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
