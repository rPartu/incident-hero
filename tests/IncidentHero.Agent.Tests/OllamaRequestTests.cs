using System.Net;
using System.Text.Json;
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;

namespace IncidentHero.Agent.Tests;

// What Ollama is actually sent, through the real client with canned HTTP responses.
public sealed class OllamaRequestTests
{
    private static OllamaApiClient Ollama(FakeHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434") });

    private static string Reply(string content) => JsonSerializer.Serialize(new
    {
        model = "any",
        created_at = "2026-12-28T12:00:00Z",
        message = new { role = "assistant", content },
        done = true,
        done_reason = "stop",
    }) + "\n";

    [Fact]
    public async Task Each_agent_sends_its_own_model_and_context_length_after_the_instructions()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.OK, Reply("findings")),
            (HttpStatusCode.OK, Reply("""{ "component": "ledger-api", "category": "query-performance", "mechanism": "x", "evidence": [], "confidence": 0.5 }""")));
        using var ollama = Ollama(handler);
        using var provider = new ServiceCollection()
            .Configure<AgentOptions>(options =>
            {
                options.Investigator = new() { Model = "first:4b", ContextLength = 1000 };
                options.Answerer = new() { Model = "second:8b", ContextLength = 2000 };
            })
            .AddSingleton(new IncidentWindow(Synthetic.Start, Synthetic.Start.AddMinutes(10)))
            .AddIncidentAgent()
            .AddSingleton<IChatClient>(ollama)
            .BuildServiceProvider();

        var result = await provider.GetRequiredService<DiagnosisRunner>().RunAsync("the instructions", TestContext.Current.CancellationToken);

        Assert.Equal("ledger-api", result.Diagnosis?.Component);
        Assert.Equal(2, handler.Bodies.Count);
        using var investigation = JsonDocument.Parse(handler.Bodies[0]);
        using var answer = JsonDocument.Parse(handler.Bodies[1]);
        AssertRequest(investigation.RootElement, "first:4b", 1000);
        AssertRequest(answer.RootElement, "second:8b", 2000);
        Assert.Equal(3, investigation.RootElement.GetProperty("tools").GetArrayLength());
        Assert.Equal(JsonValueKind.Object, answer.RootElement.GetProperty("format").ValueKind);
    }

    private static void AssertRequest(JsonElement request, string model, int contextLength)
    {
        Assert.Equal(model, request.GetProperty("model").GetString());
        Assert.Equal(contextLength, request.GetProperty("options").GetProperty("num_ctx").GetInt32());
        var messages = request.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("the instructions", messages[0].GetProperty("content").GetString());
        Assert.Single(messages, message => message.GetProperty("role").GetString() == "system");
    }

    [Theory]
    [InlineData("first:4b", "first:4b", null)]
    [InlineData("first:4b", "second:8b", "ollama pull second:8b")]
    [InlineData("second:8b", "first:4b", "ollama pull second:8b")]
    public async Task Preflight_names_whichever_agents_model_is_not_pulled(string investigator, string answerer, string? expected)
    {
        using var grafana = FakeHandler.Client(new FakeHandler((HttpStatusCode.OK, "{}")));
        using var ollama = Ollama(new FakeHandler((HttpStatusCode.OK, """{ "models": [ { "name": "first:4b" } ] }""")));
        var options = new AgentOptions { Investigator = { Model = investigator }, Answerer = { Model = answerer } };

        var problem = await Preflight.CheckAsync(grafana, ollama, options, TestContext.Current.CancellationToken);

        if (expected is null)
        {
            Assert.Null(problem);
        }
        else
        {
            Assert.EndsWith(expected, problem, StringComparison.Ordinal);
        }
    }
}
