using System.Text.Json;
using IncidentHero.Agent.Agents.Investigator.Tools;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests;

public sealed class QueryToolTests
{
    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("given", "given")]
    public async Task A_default_only_fills_in_what_the_model_left_out(string? given, string used)
    {
        var arguments = new AIFunctionArguments { ["expr"] = given };

        var result = await CallAsync(expr => expr, arguments);

        Assert.Equal(("ok", used), result);
        Assert.Equal(used, arguments["expr"]);
    }

    [Fact]
    public async Task An_error_from_the_server_is_text_the_model_can_act_on()
    {
        var error = JsonSerializer.Deserialize<JsonElement>("""{"content":[{"type":"text","text":"parse error at line 1"}],"isError":true}""");

        var result = await CallAsync(_ => error, new() { ["expr"] = "{" });

        Assert.Equal(("error", "ERROR: parse error at line 1"), result);
    }

    [Fact]
    public async Task A_server_that_fails_is_an_error_and_not_an_exception()
    {
        var result = await CallAsync(_ => throw new HttpRequestException("connection refused"), new() { ["expr"] = "up" });

        Assert.Equal(("error", "ERROR: the MCP server failed: connection refused"), result);
    }

    private static Task<(string Outcome, string Text)> CallAsync(Func<string, object> run, AIFunctionArguments arguments)
    {
        var tool = new QueryTool(AIFunctionFactory.Create((string expr) => run(expr), "query"), new Dictionary<string, object?> { ["expr"] = "default" });
        return tool.CallAsync(arguments, TestContext.Current.CancellationToken);
    }
}
