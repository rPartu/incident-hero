using IncidentHero.Agent.Incident;
using ModelContextProtocol.Client;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// The connection to Grafana's MCP server, and the few of its tools the agent gets.
public sealed class GrafanaMcp : IAsyncDisposable
{
    private const int PointsPerSeries = 20;

    private readonly McpClient _client;

    private GrafanaMcp(McpClient client, IReadOnlyList<GrafanaTool> tools)
    {
        _client = client;
        Tools = tools;
    }

    public IReadOnlyList<GrafanaTool> Tools { get; }

    // Throws NotSupportedException when the server doesn't have a tool the agent needs, for example
    // because a new version renamed it.
    public static async Task<GrafanaMcp> ConnectAsync(IClientTransport transport, IncidentWindow window, CancellationToken ct)
    {
        var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
        var served = (await client.ListToolsAsync(cancellationToken: ct)).ToDictionary(tool => tool.Name);
        var needed = NeededTools(window);
        var missing = needed.Keys.Where(name => !served.ContainsKey(name)).ToList();
        if (missing.Count > 0)
        {
            await client.DisposeAsync();
            throw new NotSupportedException($"it doesn't offer {string.Join(", ", missing)}, which the agent needs");
        }
        return new GrafanaMcp(client, [.. needed.Select(tool => new GrafanaTool(served[tool.Key], tool.Value))]);
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();

    // The tools the agent gets. They are named here, rather than taking all the server offers, because a
    // local model has a small context: the schemas of all 20 would fill about a fifth of it on every
    // turn, before any telemetry. More tools that look alike are also easier to mix up.
    // Each comes with the arguments used when the model leaves them out. The server's own defaults look
    // at the last hour, not at the incident, and return more text.
    private static Dictionary<string, Dictionary<string, object?>> NeededTools(IncidentWindow window)
    {
        var start = IncidentWindow.Format(window.Start);
        var end = IncidentWindow.Format(window.End);
        var step = Math.Max(15, (int)window.Length.TotalSeconds / PointsPerSeries);
        return new()
        {
            ["query_prometheus"] = new() { ["queryType"] = "range", ["start"] = start, ["end"] = end, ["stepSeconds"] = step },
            ["list_prometheus_metric_names"] = new() { ["limit"] = 50 },
            ["query_loki_logs"] = new() { ["start"] = start, ["end"] = end, ["stepSeconds"] = step, ["limit"] = 10, ["format"] = "compact" },
            ["search_tempo_traces"] = new() { ["start"] = start, ["end"] = end, ["limit"] = 5 },
            ["get_tempo_trace"] = [],
        };
    }
}
