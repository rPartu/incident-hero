using System.Net;
using OllamaSharp;

namespace IncidentHero.Agent.Tests;

public sealed class PreflightTests
{
    private static OllamaApiClient Ollama(FakeHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test:11434") });

    [Theory]
    [InlineData("first:4b", "first:4b", null)]
    [InlineData("first:4b", "second:8b", "ollama pull second:8b")]
    [InlineData("second:8b", "first:4b", "ollama pull second:8b")]
    public async Task A_model_that_is_not_pulled_is_named_whichever_agent_uses_it(string investigator, string answerer, string? expected)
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
