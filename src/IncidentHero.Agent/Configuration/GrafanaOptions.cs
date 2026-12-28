namespace IncidentHero.Agent.Configuration;

public sealed class GrafanaOptions
{
    // Grafana's MCP server, which the lab runs next to Grafana (see AppHost.cs).
    public Uri McpEndpoint { get; set; } = new("http://localhost:8000/mcp");
}
