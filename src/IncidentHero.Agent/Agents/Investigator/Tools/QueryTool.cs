using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// Calls one tool of the MCP server, with default arguments for those the model leaves out.
public sealed class QueryTool(AIFunction function, IReadOnlyDictionary<string, object?> defaultArguments)
{
    public AIFunction Function => function;

    // Adds the defaults to the given arguments, so the caller can record what was really sent. A failed
    // call comes back as text, so the model can correct its query and the run goes on.
    public async Task<(string Outcome, string Text)> CallAsync(AIFunctionArguments arguments, CancellationToken ct)
    {
        AddDefaults(arguments);
        try
        {
            return Read(await function.InvokeAsync(arguments, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or McpException)
        {
            return ("error", $"ERROR: the MCP server failed: {ex.Message}");
        }
    }

    private void AddDefaults(AIFunctionArguments arguments)
    {
        foreach (var (name, value) in defaultArguments)
        {
            if (!arguments.TryGetValue(name, out var given) || string.IsNullOrEmpty(given?.ToString()))
            {
                arguments[name] = value;
            }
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
}
