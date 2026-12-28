using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests.Support;

// Takes Ollama's place in DiagnosisRunnerTests: answers each request with the next scripted response,
// and keeps what it was asked. The tests check what DiagnosisRunner and the agents do, not the model.
public sealed class ScriptedChatClient(params ChatResponse[] script) : IChatClient
{
    private int _next;

    public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = [];

    public static ChatResponse ToolCall(string tool, Dictionary<string, object?> arguments) =>
        new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent($"call-{tool}", tool, arguments)]))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 },
        };

    public static ChatResponse Text(string text) =>
        new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = 200, OutputTokenCount = 20 } };

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(([.. messages], options));
        return Task.FromResult(script[_next++]);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
