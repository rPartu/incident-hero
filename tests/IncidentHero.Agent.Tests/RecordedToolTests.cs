using System.Text.Json;
using IncidentHero.Agent.Runs;
using IncidentHero.Agent.Tools;
using Microsoft.Extensions.AI;

namespace IncidentHero.Agent.Tests;

public sealed class RecordedToolTests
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

    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("given", "given")]
    public async Task A_default_only_fills_in_what_the_model_left_out(string? given, string used)
    {
        var output = await CallAsync(expr => expr, new() { ["expr"] = given }, defaults: new() { ["expr"] = "default" });

        Assert.EndsWith(used, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_error_from_the_server_is_text_the_model_can_act_on()
    {
        var output = await CallAsync(_ => Json("""{"content":[{"type":"text","text":"parse error at line 1"}],"isError":true}"""), new() { ["expr"] = "{" });

        Assert.Equal("Q1 query\nERROR: parse error at line 1", output);
        Assert.Equal("error", _recorder.Calls[0].Outcome);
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

        Assert.Equal(RecordedTool.MaxCharacters, output.Count(c => c == 'x'));
        Assert.Contains("10,000 characters in all", output, StringComparison.Ordinal);
    }

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private async Task<string> CallAsync(Func<string, object> run, Dictionary<string, object?> arguments, Dictionary<string, object?>? defaults = null, int maxCalls = 15)
    {
        var tool = new QueryTool(AIFunctionFactory.Create((string expr) => run(expr), "query"), defaults ?? []);
        var result = await new RecordedTool(tool, _recorder, maxCalls).InvokeAsync(new AIFunctionArguments(arguments), TestContext.Current.CancellationToken);
        return Assert.IsType<string>(result);
    }
}
