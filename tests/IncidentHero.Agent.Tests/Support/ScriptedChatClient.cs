using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests.Support;

// Takes Ollama's place in DiagnosisRunnerTests: answers each request with the next scripted response,
// and keeps what it was asked. The tests check what DiagnosisRunner and the agents do, not the model.
public sealed class ScriptedChatClient(params ChatResponse[] script) : IChatClient
{
    private int _next;

    // Thrown when the script has run out, as when Ollama fails late in a run.
    public Exception? FailureAtTheEnd { get; init; }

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
        return _next == script.Length && FailureAtTheEnd is not null ? throw FailureAtTheEnd : Task.FromResult(script[_next++]);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
