using IncidentHero.Agent.Agents.Investigator.Tools;
using IncidentHero.Agent.Runs;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests.Integration;

public sealed class InvestigatorToolTests
{
    private readonly RunRecorder _recorder = new();

    [Fact]
    public async Task The_model_gets_the_call_id_first_and_the_same_text_is_recorded()
    {
        var output = await CallAsync(expr => $"ran {expr}", new() { ["expr"] = "up" });

        Assert.Equal("Q1 query\nran up", output);
        var call = Assert.Single(_recorder.Calls);
        Assert.Equal(("Q1", "query", """{"expr":"up"}""", "ok", output), (call.Id, call.Tool, call.Arguments.GetRawText(), call.Outcome, call.Output));
    }

    [Fact]
    public async Task The_model_sees_and_the_record_keeps_start_and_end()
    {
        var tool = new GrafanaTool(await InMemoryMcpServer.ToolAsync("query", (string startTime) => startTime), new Dictionary<string, object?> { ["start"] = "10:00" });
        var offered = new InvestigatorTool(tool, _recorder, maxCalls: 1);

        await offered.InvokeAsync([], TestContext.Current.CancellationToken);

        Assert.Equal(["start"], offered.JsonSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name));
        Assert.Equal("""{"start":"10:00"}""", Assert.Single(_recorder.Calls).Arguments.GetRawText());
    }

    [Fact]
    public async Task A_call_past_the_limit_is_refused_without_running()
    {
        var ran = false;

        var output = await CallAsync(_ => ran = true, new() { ["expr"] = "up" }, maxCalls: 0);

        Assert.False(ran);
        Assert.Contains("LIMIT", output, StringComparison.Ordinal);
        Assert.Equal("limit", _recorder.Calls[0].Outcome);
    }

    [Fact]
    public async Task A_long_result_is_cut_and_says_so()
    {
        var output = await CallAsync(_ => new string('x', 10_000), new() { ["expr"] = "up" });

        Assert.Equal(InvestigatorTool.MaxCharacters, output.Count(c => c == 'x'));
        Assert.Contains("10,000 characters in all", output, StringComparison.Ordinal);
    }

    private async Task<string> CallAsync(Func<string, object> run, Dictionary<string, object?> arguments, int maxCalls = 15)
    {
        var tool = new GrafanaTool(await InMemoryMcpServer.ToolAsync("query", (string expr) => run(expr)), new Dictionary<string, object?>());
        var result = await new InvestigatorTool(tool, _recorder, maxCalls).InvokeAsync(new AIFunctionArguments(arguments), TestContext.Current.CancellationToken);
        return Assert.IsType<string>(result);
    }
}
