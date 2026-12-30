using IncidentHero.Agent.Agents.Investigator.Tools;
using IncidentHero.Agent.Incident;
using ModelContextProtocol.Server;

namespace IncidentHero.Agent.Tests.Integration;

public sealed class GrafanaMcpTests
{
    private static readonly string[] Needed = ["query_prometheus", "list_prometheus_metric_names", "query_loki_logs", "search_tempo_traces", "get_tempo_trace"];

    [Fact]
    public async Task The_agent_gets_only_the_tools_it_needs()
    {
        await using var grafana = await ConnectAsync([.. Needed, "analyze_loki_labels"]);

        Assert.Equal(Needed, grafana.Tools.Select(tool => tool.Function.Name));
    }

    [Fact]
    public async Task A_tool_the_server_does_not_offer_is_named()
    {
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => ConnectAsync(Needed.Except(["query_loki_logs"])));

        Assert.Equal("it doesn't offer query_loki_logs, which the agent needs", error.Message);
    }

    private static Task<GrafanaMcp> ConnectAsync(IEnumerable<string> tools) => GrafanaMcp.ConnectAsync(
        InMemoryMcpServer.Start([.. tools.Select(name => McpServerTool.Create(() => "", new() { Name = name }))]),
        IncidentWindow.Ending(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)),
        TestContext.Current.CancellationToken);
}
