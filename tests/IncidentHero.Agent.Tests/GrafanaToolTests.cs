using System.Threading.Channels;
using IncidentHero.Agent.Agents.Investigator.Tools;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IncidentHero.Agent.Tests;

public sealed class GrafanaToolTests
{
    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("given", "given")]
    public async Task A_default_only_fills_in_what_the_model_left_out(string? given, string used)
    {
        var arguments = new AIFunctionArguments { ["expr"] = given };

        var result = await CallAsync((string expr) => expr, arguments);

        Assert.Equal(("ok", used), result);
        Assert.Equal(used, arguments["expr"]);
    }

    [Fact]
    public async Task An_error_from_the_server_is_text_the_model_can_act_on()
    {
        var result = await CallAsync(
            (string expr) => new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = $"parse error in {expr}" }] },
            new() { ["expr"] = "{" });

        Assert.Equal(("error", "ERROR: parse error in {"), result);
    }

    // For example because the lab was stopped during the run.
    [Fact]
    public async Task A_lost_connection_is_an_error_and_not_an_exception()
    {
        var client = await McpClient.CreateAsync(
            new LosesConnection(InMemoryMcpServer.Start(McpServerTool.Create((string expr) => expr, new() { Name = "query" }))),
            cancellationToken: TestContext.Current.CancellationToken);
        var query = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single();

        var result = await new GrafanaTool(query, new Dictionary<string, object?>()).CallAsync(new() { ["expr"] = "up" }, TestContext.Current.CancellationToken);

        Assert.Equal(("error", "ERROR: the MCP server failed: connection refused"), result);
    }

    private static async Task<(string Outcome, string Text)> CallAsync(Delegate run, AIFunctionArguments arguments)
    {
        var tool = new GrafanaTool(await InMemoryMcpServer.ToolAsync("query", run), new Dictionary<string, object?> { ["expr"] = "default" });
        return await tool.CallAsync(arguments, TestContext.Current.CancellationToken);
    }

    // Connects like the given transport, then fails every tool call the way HTTP does.
    private sealed class LosesConnection(IClientTransport inner) : IClientTransport
    {
        public string Name => inner.Name;

        public async Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default) => new Connection(await inner.ConnectAsync(cancellationToken));

        private sealed class Connection(ITransport inner) : ITransport
        {
            public string? SessionId => inner.SessionId;

            public ChannelReader<JsonRpcMessage> MessageReader => inner.MessageReader;

            public Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default) =>
                message is JsonRpcRequest { Method: RequestMethods.ToolsCall }
                    ? throw new HttpRequestException("connection refused")
                    : inner.SendMessageAsync(message, cancellationToken);

            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }
}
