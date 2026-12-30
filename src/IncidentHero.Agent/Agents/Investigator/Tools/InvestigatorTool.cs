using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Runs;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// The tool as the model sees it. Every call can be cited and checked: it gets an ID, which starts the
// text the model gets back, and that text is recorded. It also limits how many calls a run makes and
// how long one result is, because the model's context is short.
public sealed class InvestigatorTool(GrafanaTool tool, RunRecorder recorder, int maxCalls) : DelegatingAIFunction(tool.Function)
{
    public const int MaxCharacters = 6000;

    // So a call's arguments fit on one line of the console.
    private static readonly JsonSerializerOptions OneLine = new(RunWriter.Json) { WriteIndented = false };

    public override JsonElement JsonSchema { get; } = tool.JsonSchema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var number = recorder.NextCallNumber();

        var (outcome, text) = number > maxCalls
            ? ("limit", $"LIMIT: this run's {maxCalls} queries are used up. Answer with what you have found.")
            : await tool.CallAsync(arguments, cancellationToken);

        var output = $"Q{number} {Name}\n{Shorten(text)}";
        recorder.Add(new ToolCall($"Q{number}", Name, JsonSerializer.SerializeToElement(arguments, OneLine), outcome, output, stopwatch.ElapsedMilliseconds));
        return output;
    }

    private static string Shorten(string text) => text.Length <= MaxCharacters
        ? text
        : $"{text[..MaxCharacters]}\n... cut here: {text.Length:N0} characters in all. Narrow the query to see the rest.";
}
