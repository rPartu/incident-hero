using System.IO.Pipelines;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IncidentHero.Agent.Tests.Support;

// Takes the place of Grafana's MCP server: a real MCP server with the given tools, in the test's own
// process, so the agent's tools are tested through the real client.
public static class InMemoryMcpServer
{
    // What a client connects with.
    public static IClientTransport Start(params McpServerTool[] tools)
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            new McpServerOptions { ToolCollection = [.. tools] });
        _ = server.RunAsync();
        return new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream());
    }

    // A server with one tool, connected to, for a test that only needs the tool.
    public static async Task<McpClientTool> ToolAsync(string name, Delegate run)
    {
        var client = await McpClient.CreateAsync(Start(McpServerTool.Create(run, new() { Name = name })), cancellationToken: TestContext.Current.CancellationToken);
        return (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single();
    }
}
