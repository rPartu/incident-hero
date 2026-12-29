using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Runs;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp.Models.Exceptions;

namespace IncidentHero.Agent.Diagnosis;

// One diagnosis, in two calls to the model, or three:
//   1. the investigation: the investigator agent, with the query tools, until it answers without a
//      tool call;
//   2. the structured answer: the answerer agent, with no tools, given everything the first call saw;
//   3. one correction, by the answerer, only if some of the evidence was flagged.
// The agents themselves are built in Agents/; this class only runs them and reads the answer.
public sealed class DiagnosisRunner(
    [FromKeyedServices(InvestigatorAgent.Name)] AIAgent investigator,
    [FromKeyedServices(AnswererAgent.Name)] AIAgent answerer,
    RunRecorder recorder)
{
    // camelCase names, read case-insensitively, for the schema the model fills in and for reading it.
    private static readonly JsonSerializerOptions AnswerJson = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    // The correction mostly copies text. A thinking model can spend its whole output limit thinking about
    // it, and answer nothing. The rest of the answerer's settings still apply.
    private static readonly ChatClientAgentRunOptions WithoutThinking = new(new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None } });

    // The instructions describe this run (its window and what the lab's telemetry holds), so they are
    // sent as the conversation's system message rather than built into the agents.
    public async Task<RunResult> RunAsync(string instructions, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();

        var briefing = new ChatMessage(ChatRole.System, instructions);
        var task = new ChatMessage(ChatRole.User, Instructions.Task);
        var investigation = await investigator.RunAsync([briefing, task], cancellationToken: ct);

        var history = new List<ChatMessage> { briefing, task };
        history.AddRange(investigation.Messages);
        history.Add(new ChatMessage(ChatRole.User, Instructions.AnswerRequest));
        var answer = await answerer.RunAsync<Diagnosis>(history, serializerOptions: AnswerJson, cancellationToken: ct);

        Diagnosis? diagnosis = null;
        string? failure = null;
        string? replacedComponent = null;
        try
        {
            diagnosis = answer.Result;
            if (diagnosis?.Evidence is not { Count: > 0 })
            {
                failure = "The answer had no diagnosis or no evidence.";
                diagnosis = null;
            }
            else if (diagnosis.Category == Category.NoFault)
            {
                // Nothing is at fault, so a component named here, usually the last one looked at, says
                // nothing. The run record keeps it.
                replacedComponent = IsNone(diagnosis.Component) ? null : diagnosis.Component;
                diagnosis = diagnosis with { Component = Diagnosis.NoComponent };
            }
            else if (IsNone(diagnosis.Component))
            {
                // It says that something is wrong but not where, so it can't be graded.
                failure = $"The answer has the category {diagnosis.Category} but names the component '{diagnosis.Component}'.";
                diagnosis = null;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            failure = $"The answer couldn't be read as a diagnosis: {ex.Message}";
        }

        IReadOnlyList<InventedEvidence> invented = diagnosis is null ? [] : CitationVerifier.Find(diagnosis.Evidence, recorder);
        Correction? correction = null;
        if (diagnosis is not null && invented.Count > 0)
        {
            (diagnosis, correction) = await CorrectAsync(diagnosis, invented, ct);
        }

        return new RunResult(
            diagnosis,
            failure,
            diagnosis is null ? answer.Text : null,
            investigation.Text,
            invented,
            correction,
            Usage(investigation.Usage),
            Usage(answer.Usage),
            stopwatch.Elapsed)
        {
            ReplacedComponent = replacedComponent,
        };
    }

    // The model server is down, returned an error or took too long.
    public static bool IsModelServerFailure(Exception ex) =>
        ex is HttpRequestException or OllamaException || ex.InnerException is TimeoutException;

    // The diagnosis with its evidence corrected, or as it was if the correction can't be used: a run that
    // already has an answer isn't lost because of this extra call.
    private async Task<(Diagnosis Diagnosis, Correction Correction)> CorrectAsync(Diagnosis diagnosis, IReadOnlyList<InventedEvidence> invented, CancellationToken ct)
    {
        var request = new ChatMessage(ChatRole.User, Instructions.Correction(diagnosis.Evidence, invented, recorder));
        var tokens = new TokenUsage(null, null);
        string failure;
        try
        {
            var reply = await answerer.RunAsync<EvidenceCorrection>([request], serializerOptions: AnswerJson, options: WithoutThinking, cancellationToken: ct);
            tokens = Usage(reply.Usage);
            if (reply.Result?.Evidence is { Count: > 0 } evidence)
            {
                return (diagnosis with { Evidence = evidence }, new Correction(diagnosis.Evidence, CitationVerifier.Find(evidence, recorder), null, tokens));
            }
            failure = "The correction had no evidence.";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            failure = $"The correction couldn't be read as evidence: {ex.Message}";
        }
        catch (Exception ex) when (IsModelServerFailure(ex))
        {
            failure = $"The model server failed: {ex.Message}";
        }
        return (diagnosis, new Correction(diagnosis.Evidence, invented, failure, tokens));
    }

    private static bool IsNone(string component) => string.Equals(component, Diagnosis.NoComponent, StringComparison.OrdinalIgnoreCase);

    private static TokenUsage Usage(UsageDetails? usage) => new(usage?.InputTokenCount, usage?.OutputTokenCount);
}
