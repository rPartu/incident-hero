using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// Calls one tool of Grafana's MCP server, with default arguments for those the model leaves out.
// The server names the time range differently from tool to tool (startTime, startRfc3339, start), and a
// small model mixes them up. So the model only ever sees start and end, and this class translates.
public sealed class GrafanaTool(McpClientTool tool, IReadOnlyDictionary<string, object?> defaultArguments)
{
    private const string Start = "start";
    private const string End = "end";

    // The same as ours when the tool already uses them, or has no time range.
    private readonly string _serverStart = ServerName(tool, Start);
    private readonly string _serverEnd = ServerName(tool, End);

    public AIFunction Function => tool;

    public JsonElement JsonSchema => JsonElement.Parse(WithOurNames(tool.JsonSchema.GetRawText()));

    // Adds the defaults to the given arguments, so the caller can record what was asked for. A failed
    // call comes back as text, so the model can correct its query and the run goes on.
    public async Task<(string Outcome, string Text)> CallAsync(AIFunctionArguments arguments, CancellationToken ct)
    {
        // The model may still use the server's own name. Left alone, the default would be sent under the
        // same name, and the query could run over the wrong range.
        UseOurName(arguments, _serverStart, Start);
        UseOurName(arguments, _serverEnd, End);
        AddDefaults(arguments);
        var sent = arguments.ToDictionary(argument => argument.Key switch { Start => _serverStart, End => _serverEnd, var name => name }, argument => argument.Value);
        try
        {
            var result = await tool.CallAsync(sent, cancellationToken: ct);
            // Errors list the valid arguments, and a cut result says how to narrow the time range.
            var text = WithOurNames(string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
            return result.IsError == true ? ("error", $"ERROR: {text}") : ("ok", text);
        }
        catch (Exception ex) when (ex is HttpRequestException or McpException)
        {
            return ("error", $"ERROR: the MCP server failed: {ex.Message}");
        }
    }

    // In all of the server's tools, only the time range has names that begin like this.
    private static string ServerName(McpClientTool tool, string ours) =>
        tool.JsonSchema.GetProperty("properties").EnumerateObject()
            .Select(property => property.Name)
            .FirstOrDefault(name => name.StartsWith(ours, StringComparison.Ordinal)) ?? ours;

    private static void UseOurName(AIFunctionArguments arguments, string server, string ours)
    {
        if (server != ours && arguments.Remove(server, out var value))
        {
            arguments.TryAdd(ours, value);
        }
    }

    private string WithOurNames(string text) =>
        text.Replace(_serverStart, Start, StringComparison.Ordinal).Replace(_serverEnd, End, StringComparison.Ordinal);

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
