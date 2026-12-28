using System.Text.Json;
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Incident;
using IncidentHero.Agent.Runs;
using IncidentHero.Agent.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp.Models;

namespace IncidentHero.Agent.Tests;

// The agent loop with a scripted model: one query, then findings, then the structured answer.
public sealed class DiagnosisRunnerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly IncidentWindow Window = new(Start, Start.AddMinutes(10));

    private static async Task<(RunResult Result, RunRecorder Recorder, ScriptedChatClient Model)> RunAsync(string answer)
    {
        var model = new ScriptedChatClient(
            ScriptedChatClient.ToolCall("query_prometheus", new() { ["expr"] = "sum by (service_name) (rate(http_server_request_duration_seconds_count[1m]))" }),
            ScriptedChatClient.Text("ledger-api's settle route answers 200 at 20/s (Q1)."),
            ScriptedChatClient.Text(answer));
        var queryPrometheus = AIFunctionFactory.Create((string expr) => """{"http_route":"/entries/{entryId:guid}/settle","status":"200"}""", "query_prometheus");
        var services = new ServiceCollection()
            .Configure<AgentOptions>(options =>
            {
                options.Investigator = new() { Model = "first:4b", ContextLength = 1000 };
                options.Answerer = new() { Model = "second:8b", ContextLength = 2000 };
            })
            .AddIncidentAgent([new QueryTool(queryPrometheus, new Dictionary<string, object?>())])
            // The scripted model in place of Ollama.
            .AddSingleton<IChatClient>(model);
        using var provider = services.BuildServiceProvider();
        var recorder = provider.GetRequiredService<RunRecorder>();

        var result = await provider.GetRequiredService<DiagnosisRunner>().RunAsync("instructions", TestContext.Current.CancellationToken);
        return (result, recorder, model);
    }

    [Fact]
    public async Task A_diagnosis_with_real_and_invented_citations_flags_only_the_invented()
    {
        var (result, recorder, model) = await RunAsync("""
            {
              "component": "ledger-api",
              "category": "query-performance",
              "mechanism": "A lookup scans the whole table.",
              "evidence": [
                { "callId": "Q1", "quote": "/entries/{entryId:guid}/settle", "observation": "The settle route is listed." },
                { "callId": "Q1", "quote": "p95 4.2 s", "observation": "Made up." },
                { "callId": "Q7", "quote": "anything", "observation": "No such call." }
              ],
              "confidence": 60
            }
            """);

        Assert.Null(result.Failure);
        Assert.Equal(Category.QueryPerformance, result.Diagnosis!.Category);
        Assert.Equal("ledger-api", result.Diagnosis.Component);
        Assert.Equal(
            [("Q1", "quote not found in the call's output"), ("Q7", "no such call in this run")],
            result.InventedEvidence.Select(item => (item.CallId, item.Reason)));
        var call = Assert.Single(recorder.Calls);
        Assert.Equal("query_prometheus", call.Tool);
        // Both investigation turns: the tool call (100) and the findings (200).
        Assert.Equal(300, result.InvestigationTokens.Input);
        Assert.Equal("ledger-api's settle route answers 200 at 20/s (Q1).", result.Findings);

        // The investigation has the tools and the run's instructions as its system message.
        var (firstMessages, firstOptions) = model.Requests[0];
        Assert.Equal(["query_prometheus"], firstOptions?.Tools?.Select(tool => tool.Name));
        Assert.Equal(("first:4b", 1000), ModelSettings(firstOptions));
        Assert.Equal((ChatRole.System, "instructions"), (firstMessages[0].Role, firstMessages[0].Text));

        // The answer is asked for without tools, with everything the investigation saw.
        var (messages, options) = model.Requests[^1];
        Assert.Null(options?.Tools);
        Assert.Equal(("second:8b", 2000), ModelSettings(options));
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Contains(messages, message => message.Contents.OfType<FunctionResultContent>().Any());
        Assert.Equal(Instructions.AnswerRequest, messages[^1].Text);
    }

    [Fact]
    public async Task An_answer_with_a_category_off_the_list_fails_and_keeps_the_raw_answer()
    {
        const string answer = """{ "component": "ledger-api", "category": "cosmic-rays", "mechanism": "x", "evidence": [], "confidence": 10 }""";

        var (result, _, _) = await RunAsync(answer);

        Assert.Null(result.Diagnosis);
        Assert.NotNull(result.Failure);
        Assert.Equal(answer, result.RawAnswer);
    }

    [Fact]
    public void The_run_is_saved_with_its_calls_and_no_diagnosis_file_when_it_failed()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-run-{Guid.NewGuid():N}");
        try
        {
            var recorder = new RunRecorder();
            recorder.Add(new ToolCall("Q1", "query_logs", JsonSerializer.SerializeToElement(new { logql = "{x=\"1\"" }), "error", "Q1 logs ...", 12));
            var failed = new RunResult(null, "The answer couldn't be read as a diagnosis.", "not json", "findings", [], new(1, 2), new(3, 4), TimeSpan.FromSeconds(5));

            var folder = RunWriter.Write(root, Start, Models("qwen3.5:4b", "qwen3:8b"), Window, failed, recorder);

            Assert.False(File.Exists(Path.Combine(folder, "diagnosis.json")));
            Assert.Equal("not json", File.ReadAllText(Path.Combine(folder, "raw-answer.txt")));
            var record = File.ReadAllText(Path.Combine(folder, "run.json"));
            Assert.Contains("\"failedCalls\": {\n    \"query_logs\": 1\n  }", record.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains("\"output\": \"Q1 logs ...\"", record, StringComparison.Ordinal);
            Assert.Contains("\"investigator\": \"qwen3.5:4b\"", record, StringComparison.Ordinal);
            Assert.Contains("\"answerer\": \"qwen3:8b\"", record, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static (string? Model, object? ContextLength) ModelSettings(ChatOptions? options) =>
        (options?.ModelId, options?.AdditionalProperties?[OllamaOption.NumCtx.Name]);

    private static AgentOptions Models(string investigator, string answerer) => new()
    {
        Investigator = { Model = investigator },
        Answerer = { Model = answerer },
    };
}
