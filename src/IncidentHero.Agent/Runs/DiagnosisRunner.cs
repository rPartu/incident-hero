using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Agents.Analyst;
using IncidentHero.Agent.Agents.Investigator;
using IncidentHero.Agent.Diagnosis;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IncidentHero.Agent.Runs;

// One diagnosis, in two calls to the model:
//   1. the investigation: the investigator agent, with the query tools, until it answers without a
//      tool call;
//   2. the structured answer: the analyst agent, with no tools, given everything the first call saw.
// The agents themselves are built in Agents/; this class only runs them and reads the answer.
public sealed class DiagnosisRunner(
    [FromKeyedServices(InvestigatorAgent.Name)] AIAgent investigator,
    [FromKeyedServices(AnalystAgent.Name)] AIAgent analyst,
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
        var task = new ChatMessage(ChatRole.User, InvestigatorPrompt.Task);
        var investigation = await investigator.RunAsync([briefing, task], cancellationToken: ct);

        var history = new List<ChatMessage> { briefing, task };
        history.AddRange(investigation.Messages);
        history.Add(new ChatMessage(ChatRole.User, AnalystPrompt.Request));
        var answer = await analyst.RunAsync<Diagnosis.Diagnosis>(history, serializerOptions: AnswerJson, cancellationToken: ct);

        Diagnosis.Diagnosis? diagnosis = null;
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
                diagnosis = diagnosis with { Component = Diagnosis.Diagnosis.NoComponent };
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

        return new RunResult(
            diagnosis,
            failure,
            diagnosis is null ? answer.Text : null,
            investigation.Text,
            diagnosis is null ? [] : CitationVerifier.Find(diagnosis.Evidence, recorder),
            Usage(investigation.Usage),
            Usage(answer.Usage),
            stopwatch.Elapsed)
        {
            ReplacedComponent = replacedComponent,
        };
    }

    private static bool IsNone(string component) => string.Equals(component, Diagnosis.Diagnosis.NoComponent, StringComparison.OrdinalIgnoreCase);

    private static TokenUsage Usage(UsageDetails? usage) => new(usage?.InputTokenCount, usage?.OutputTokenCount);
}
