using System.Diagnostics;
using System.Text.Json;
using IncidentHero.Agent.Runs;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace IncidentHero.Agent.Tools;

// Wraps a tool of the MCP server so that every call can be cited and checked: it gives the call an ID,
// which starts the text the model gets back, and records that text. It also limits how many calls a
// run makes and how long one result is, because the model's context is short.
public sealed class RecordedTool(QueryTool tool, RunRecorder recorder, int maxCalls) : DelegatingAIFunction(tool.Function)
{
    public const int MaxCharacters = 6000;

    // So a call's arguments fit on one line of the console.
    private static readonly JsonSerializerOptions OneLine = new(RunWriter.Json) { WriteIndented = false };

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var number = recorder.NextCallNumber();
        AddDefaults(arguments);

        var (outcome, text) = number > maxCalls
            ? ("limit", $"LIMIT: this run's {maxCalls} queries are used up. Answer with what you have found.")
            : await RunAsync(arguments, cancellationToken);

        var output = $"Q{number} {Name}\n{Shorten(text)}";
        recorder.Add(new ToolCall($"Q{number}", Name, JsonSerializer.SerializeToElement(arguments, OneLine), outcome, output, stopwatch.ElapsedMilliseconds));
        return output;
    }

    // A failed call comes back as text, so the model can correct its query and the run goes on.
    private async Task<(string Outcome, string Text)> RunAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        try
        {
            return Read(await base.InvokeCoreAsync(arguments, cancellationToken));
        }
        catch (Exception ex) when (ex is HttpRequestException or McpException)
        {
            return ("error", $"ERROR: the MCP server failed: {ex.Message}");
        }
    }

    // The MCP client returns a plain text result as TextContent, and anything else, errors included, as
    // the whole MCP result in JSON.
    private static (string Outcome, string Text) Read(object? result)
    {
        if (result is not JsonElement { ValueKind: JsonValueKind.Object } json)
        {
            return ("ok", result is TextContent content ? content.Text : result?.ToString() ?? "");
        }
        var mcpResult = json.Deserialize<CallToolResult>(McpJsonUtilities.DefaultOptions)!;
        var text = string.Join('\n', mcpResult.Content.OfType<TextContentBlock>().Select(block => block.Text));
        return mcpResult.IsError == true ? ("error", $"ERROR: {text}") : ("ok", text);
    }

    private void AddDefaults(AIFunctionArguments arguments)
    {
        foreach (var (name, value) in tool.DefaultArguments)
        {
            if (!arguments.TryGetValue(name, out var given) || string.IsNullOrEmpty(given?.ToString()))
            {
                arguments[name] = value;
            }
        }
    }

    private static string Shorten(string text) => text.Length <= MaxCharacters
        ? text
        : $"{text[..MaxCharacters]}\n... cut here: {text.Length:N0} characters in all. Narrow the query to see the rest.";
}
