using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// Calls one tool of Grafana's MCP server, with default arguments for those the model leaves out.
public sealed class GrafanaTool(McpClientTool tool, IReadOnlyDictionary<string, object?> defaultArguments)
{
    public AIFunction Function => tool;

    // Adds the defaults to the given arguments, so the caller can record what was really sent. A failed
    // call comes back as text, so the model can correct its query and the run goes on.
    public async Task<(string Outcome, string Text)> CallAsync(AIFunctionArguments arguments, CancellationToken ct)
    {
        AddDefaults(arguments);
        try
        {
            var result = await tool.CallAsync(arguments, cancellationToken: ct);
            var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            return result.IsError == true ? ("error", $"ERROR: {text}") : ("ok", text);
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
}
