using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Diagnosis;

public sealed record TokenUsage(long? Input, long? Output);

public sealed record RunResult(
    Diagnosis? Diagnosis,
    string? Failure,
    string? RawAnswer,
    string Findings,
    IReadOnlyList<InventedEvidence> InventedEvidence,
    TokenUsage InvestigationTokens,
    TokenUsage AnswerTokens,
    TimeSpan Duration);

// One diagnosis, in two calls to the model:
//   1. the investigation, with the three query tools, until the model answers without a tool call;
//   2. the structured answer, from an agent with the same instructions and no tools, given everything
//      the first call saw. Asking for JSON and tools in the same turn can stop a small model from
//      calling tools at all, because Ollama constrains every token of a turn to the JSON schema.
public static class DiagnosisRun
{
    // camelCase names, read case-insensitively, for the schema the model fills in and for reading it.
    private static readonly JsonSerializerOptions AnswerJson = new(JsonSerializerDefaults.Web);

    public static async Task<RunResult> RunAsync(
        IChatClient model, Action<ChatOptions> configureModel, TelemetryTools tools, RunRecorder recorder,
        string instructions, int maxToolCalls, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();

        var investigatorOptions = Options(instructions, configureModel);
        investigatorOptions.Tools =
        [
            AIFunctionFactory.Create(tools.QueryLogs, "query_logs"),
            AIFunctionFactory.Create(tools.QueryMetrics, "query_metrics"),
            AIFunctionFactory.Create(tools.QueryTraces, "query_traces"),
        ];

        // The function-invoking client runs the tool calls the model asks for and sends the results
        // back. Built here, rather than left to the agent's defaults, to bound the loop: the tools
        // refuse past maxToolCalls, and this stops a model that keeps calling anyway.
        var withTools = model.AsBuilder()
            .UseFunctionInvocation(configure: client => client.MaximumIterationsPerRequest = maxToolCalls + 2)
            .Build();
        var investigator = new ChatClientAgent(withTools, new ChatClientAgentOptions
        {
            Name = "investigator",
            ChatOptions = investigatorOptions,
            UseProvidedChatClientAsIs = true,
        });

        var task = new ChatMessage(ChatRole.User, Instructions.Task);
        var investigation = await investigator.RunAsync([task], cancellationToken: ct);

        var answerer = new ChatClientAgent(model, new ChatClientAgentOptions
        {
            Name = "answerer",
            ChatOptions = Options(instructions, configureModel),
            UseProvidedChatClientAsIs = true,
        });
        var history = new List<ChatMessage> { task };
        history.AddRange(investigation.Messages);
        history.Add(new ChatMessage(ChatRole.User, Instructions.AnswerRequest));
        var answer = await answerer.RunAsync<Diagnosis>(history, serializerOptions: AnswerJson, cancellationToken: ct);

        Diagnosis? diagnosis = null;
        string? failure = null;
        try
        {
            diagnosis = answer.Result;
            if (diagnosis is null || diagnosis.Evidence is null)
            {
                failure = "The answer had no diagnosis or no evidence.";
                diagnosis = null;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            failure = $"The answer couldn't be read as a diagnosis: {ex.Message}";
        }

        return new RunResult(
            diagnosis,
            failure,
            diagnosis is null ? answer.Text : null,
            investigation.Text,
            diagnosis is null ? [] : CitationCheck.Find(diagnosis, recorder),
            Usage(investigation.Usage),
            Usage(answer.Usage),
            stopwatch.Elapsed);
    }

    private static ChatOptions Options(string instructions, Action<ChatOptions> configureModel)
    {
        var options = new ChatOptions { Instructions = instructions };
        configureModel(options);
        return options;
    }

    private static TokenUsage Usage(UsageDetails? usage) => new(usage?.InputTokenCount, usage?.OutputTokenCount);
}
