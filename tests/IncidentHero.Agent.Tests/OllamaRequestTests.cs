using System.Net;
using System.Text.Json;
using IncidentHero.Agent.Agents.Analyst;
using IncidentHero.Agent.Agents.Investigator;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Runs;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace IncidentHero.Agent.Tests;

// What is really sent to Ollama, for a setting that OllamaSharp has to translate.
public sealed class OllamaRequestTests
{
    [Fact]
    public async Task The_analyst_turns_thinking_off_and_the_investigator_leaves_it_on()
    {
        var analyst = await SentByAsync(model => AnalystAgent.Create(model, new ModelOptions { Model = "m" }));
        var investigator = await SentByAsync(model => InvestigatorAgent.Create(model, new InvestigatorOptions { Model = "m" }, [], new RunRecorder()));

        Assert.False(analyst.GetProperty("think").GetBoolean());
        // Not sent, or null: Ollama then lets a model that can think do so.
        Assert.False(investigator.TryGetProperty("think", out var think) && think.ValueKind != JsonValueKind.Null);
    }

    private static async Task<JsonElement> SentByAsync(Func<IChatClient, AIAgent> create)
    {
        using var ollama = new FakeOllama();
        using var http = new HttpClient(ollama) { BaseAddress = new Uri("http://ollama") };
        using var client = new OllamaApiClient(http);
        await create(client).RunAsync("hello", cancellationToken: TestContext.Current.CancellationToken);
        return JsonElement.Parse(ollama.Request!);
    }

    private sealed class FakeOllama : HttpMessageHandler
    {
        public string? Request { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"model":"m","message":{"role":"assistant","content":"hi"},"done":true}""" + "\n"),
            };
        }
    }
}
