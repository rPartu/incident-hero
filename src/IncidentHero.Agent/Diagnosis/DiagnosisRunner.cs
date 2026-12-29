using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Runs;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IncidentHero.Agent.Diagnosis;

// One diagnosis, in two calls to the model:
//   1. the investigation: the investigator agent, with the query tools, until it answers without a
//      tool call;
//   2. the structured answer: the answerer agent, with no tools, given everything the first call saw.
// The agents themselves are built in Agents/; this class only runs them and reads the answer.
public sealed class DiagnosisRunner(
    [FromKeyedServices(InvestigatorAgent.Name)] AIAgent investigator,
    [FromKeyedServices(AnswererAgent.Name)] AIAgent answerer,
    RunRecorder recorder)
{
    // camelCase names, read case-insensitively, for the schema the model fills in and for reading it.
    private static readonly JsonSerializerOptions AnswerJson = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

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
        try
        {
            diagnosis = answer.Result;
            if (diagnosis?.Evidence is not { Count: > 0 })
            {
                failure = "The answer had no diagnosis or no evidence.";
                diagnosis = null;
            }
            else if (!ComponentFitsCategory(diagnosis))
            {
                failure = $"The answer names the component '{diagnosis.Component}' with the category {diagnosis.Category}: no-fault goes with none, and every other category with a component.";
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
            diagnosis is null ? [] : CitationVerifier.Find(diagnosis, recorder),
            Usage(investigation.Usage),
            Usage(answer.Usage),
            stopwatch.Elapsed);
    }

    // Any other pairing, such as payments-api with no-fault, can't be graded.
    private static bool ComponentFitsCategory(Diagnosis diagnosis) =>
        string.Equals(diagnosis.Component, Diagnosis.NoComponent, StringComparison.OrdinalIgnoreCase) == (diagnosis.Category == Category.NoFault);

    private static TokenUsage Usage(UsageDetails? usage) => new(usage?.InputTokenCount, usage?.OutputTokenCount);
}
