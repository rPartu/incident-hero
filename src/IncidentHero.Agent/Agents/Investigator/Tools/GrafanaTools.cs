using IncidentHero.Agent.Incident;
using ModelContextProtocol.Client;

namespace IncidentHero.Agent.Agents.Investigator.Tools;

// The connection to Grafana's MCP server, and the few of its tools the agent gets. The server offers
// about 20; every description takes up some of the model's context, so only these are passed on.
public sealed class GrafanaTools : IAsyncDisposable
{
    private const int PointsPerSeries = 20;

    private readonly McpClient _client;

    private GrafanaTools(McpClient client, IReadOnlyList<QueryTool> tools)
    {
        _client = client;
        Tools = tools;
    }

    public IReadOnlyList<QueryTool> Tools { get; }

    public static async Task<GrafanaTools> ConnectAsync(Uri endpoint, IncidentWindow window, CancellationToken ct)
    {
        var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions { Endpoint = endpoint }), cancellationToken: ct);
        var offered = await client.ListToolsAsync(cancellationToken: ct);
        return new GrafanaTools(client, [.. DefaultArguments(window).Select(tool => new QueryTool(offered.Single(o => o.Name == tool.Key), tool.Value))]);
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();

    // The tools the agent gets, each with the arguments used when the model leaves them out. The
    // server's own defaults look at the last hour, not at the incident, and return more text.
    private static Dictionary<string, Dictionary<string, object?>> DefaultArguments(IncidentWindow window)
    {
        var start = IncidentWindow.Format(window.Start);
        var end = IncidentWindow.Format(window.End);
        var step = Math.Max(15, (int)window.Length.TotalSeconds / PointsPerSeries);
        return new()
        {
            ["query_prometheus"] = new() { ["queryType"] = "range", ["startTime"] = start, ["endTime"] = end, ["stepSeconds"] = step },
            ["list_prometheus_metric_names"] = new() { ["limit"] = 50 },
            ["query_loki_logs"] = new() { ["startRfc3339"] = start, ["endRfc3339"] = end, ["stepSeconds"] = step, ["limit"] = 10, ["format"] = "compact" },
            ["search_tempo_traces"] = new() { ["start"] = start, ["end"] = end, ["limit"] = 5 },
            ["get_tempo_trace"] = [],
        };
    }
}
