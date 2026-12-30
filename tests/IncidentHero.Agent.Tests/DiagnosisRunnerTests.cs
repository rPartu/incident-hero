using System.Text.Json;
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Agents.Analyst;
using IncidentHero.Agent.Agents.Investigator;
using IncidentHero.Agent.Agents.Investigator.Tools;
using IncidentHero.Agent.Analysis;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Incident;
using IncidentHero.Agent.Runs;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp.Models;

namespace IncidentHero.Agent.Tests;

// The agent loop with a scripted model: one query, then findings, then the structured answer.
public sealed class DiagnosisRunnerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly IncidentWindow Window = new(Start, Start.AddMinutes(10));

    private static Task<(RunResult Result, RunRecorder Recorder, ScriptedChatClient Model)> RunAsync(string answer) =>
        RunAsync(15, Query(), ScriptedChatClient.Text("ledger-api's settle route answers 200 at 20/s (Q1)."), ScriptedChatClient.Text(answer));

    private static ChatResponse Query(int times = 1) =>
        ScriptedChatClient.ToolCall("query_prometheus", new() { ["expr"] = "sum by (service_name) (rate(http_server_request_duration_seconds_count[1m]))" }, times);

    private static async Task<(RunResult Result, RunRecorder Recorder, ScriptedChatClient Model)> RunAsync(int maxToolCalls, params ChatResponse[] script)
    {
        // A request past the end of the script fails the test.
        var model = new ScriptedChatClient(script);
        var queryPrometheus = await InMemoryMcpServer.ToolAsync("query_prometheus", (string expr) => """{"http_route":"/entries/{entryId:guid}/settle","status":"200"}""");
        var services = new ServiceCollection()
            .Configure<AgentOptions>(options =>
            {
                options.Investigator = new() { Model = "first:4b", ContextLength = 1000, MaxToolCalls = maxToolCalls };
                options.Analyst = new() { Model = "second:8b", ContextLength = 2000 };
            })
            .AddIncidentAgent([new GrafanaTool(queryPrometheus, new Dictionary<string, object?>())])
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
              ]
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

        // It wrote its findings with queries left, so it isn't asked for them.
        Assert.Equal(["query_prometheus"], model.Requests[1].Options?.Tools?.Select(tool => tool.Name));
        Assert.DoesNotContain(model.Requests, request => AsksForFindings(request));

        // The answer is asked for without tools, with everything the investigation saw.
        var (messages, options) = model.Requests[2];
        Assert.Null(options?.Tools);
        Assert.Equal(("second:8b", 2000), ModelSettings(options));
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Contains(messages, message => message.Contents.OfType<FunctionResultContent>().Any());
        Assert.Equal(AnalystPrompt.Request, messages[^1].Text);
    }

    [Fact]
    public async Task Findings_are_asked_for_once_the_queries_are_used_up()
    {
        var (result, recorder, model) = await RunAsync(1, Query(), ScriptedChatClient.Text("All is well (Q1)."), ScriptedChatClient.Text(Answer("none", "no-fault")));

        Assert.Equal(["ok"], recorder.Calls.Select(call => call.Outcome));
        Assert.False(AsksForFindings(model.Requests[0]));
        Assert.True(AsksForFindings(model.Requests[1]));
        Assert.Equal("All is well (Q1).", result.Findings);
        Assert.Contains(model.Requests[2].Messages, message => message.Text == "All is well (Q1).");
        Assert.NotNull(result.Diagnosis);
    }

    [Fact]
    public async Task Queries_past_the_limit_in_one_turn_are_refused_and_then_findings_are_asked_for()
    {
        var (result, recorder, model) = await RunAsync(2, Query(times: 3), ScriptedChatClient.Text("All is well (Q1)."), ScriptedChatClient.Text(Answer("none", "no-fault")));

        Assert.Equal(["ok", "ok", "limit"], recorder.Calls.Select(call => call.Outcome));
        Assert.True(AsksForFindings(model.Requests[1]));
        Assert.Equal("All is well (Q1).", result.Findings);
    }

    [Fact]
    public async Task A_model_that_only_ever_asks_for_queries_is_stopped_and_the_run_goes_on()
    {
        var (result, recorder, model) = await RunAsync(1, Query(), Query(), Query(), Query(), ScriptedChatClient.Text(Answer("none", "no-fault")));

        Assert.Equal(["ok", "limit", "limit"], recorder.Calls.Select(call => call.Outcome));
        Assert.Equal([false, true, true, true, false], model.Requests.Select(AsksForFindings));
        Assert.Equal("", result.Findings);
        Assert.NotNull(result.Diagnosis);
    }

    [Fact]
    public async Task Only_the_analyst_answers_without_thinking()
    {
        var (_, _, model) = await RunAsync(Answer("none", "no-fault"));

        Assert.Equal([null, null, ReasoningEffort.None], model.Requests.Select(request => request.Options?.Reasoning?.Effort));
    }

    [Fact]
    public async Task An_answer_with_a_category_off_the_list_fails_and_keeps_the_raw_answer()
    {
        const string answer = """{ "component": "ledger-api", "category": "cosmic-rays", "mechanism": "x", "evidence": [] }""";

        var (result, _, _) = await RunAsync(answer);

        Assert.Null(result.Diagnosis);
        Assert.NotNull(result.Failure);
        Assert.Equal(answer, result.RawAnswer);
    }

    [Fact]
    public async Task A_healthy_lab_can_be_answered_with_no_fault()
    {
        var (result, _, _) = await RunAsync(Answer("none", "no-fault"));

        Assert.Null(result.Failure);
        Assert.Equal(("none", Category.NoFault), (result.Diagnosis!.Component, result.Diagnosis.Category));
        Assert.Empty(result.InventedEvidence);
        Assert.Null(result.ReplacedComponent);
    }

    [Fact]
    public async Task A_component_named_with_no_fault_is_saved_as_none_and_kept_in_the_run_record()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-run-{Guid.NewGuid():N}");
        try
        {
            // The evidence is still checked.
            var (result, recorder, _) = await RunAsync(Answer("settlement-worker", "no-fault", "p95 4.2 s"));

            var folder = RunWriter.Write(root, Start, Models("first:4b", "second:8b"), Window, result, recorder);

            Assert.Null(result.Failure);
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "diagnosis.json")));
            Assert.Equal("none", saved.RootElement.GetProperty("component").GetString());
            Assert.Equal("no-fault", saved.RootElement.GetProperty("category").GetString());
            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "run.json")));
            Assert.Equal("settlement-worker", record.RootElement.GetProperty("replacedComponent").GetString());
            Assert.Equal("p95 4.2 s", Assert.Single(record.RootElement.GetProperty("inventedEvidence").EnumerateArray()).GetProperty("quote").GetString());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task A_fault_without_a_component_fails_and_keeps_the_raw_answer()
    {
        var answer = Answer("none", "query-performance");

        var (result, _, _) = await RunAsync(answer);

        Assert.Null(result.Diagnosis);
        Assert.Contains("'none'", result.Failure, StringComparison.Ordinal);
        Assert.Equal(answer, result.RawAnswer);
    }

    [Theory]
    [InlineData("""{ "component": "none", "category": "no-fault", "mechanism": "x" }""")]
    [InlineData("""{ "component": "none", "category": "no-fault", "mechanism": "x", "evidence": [] }""")]
    public async Task An_answer_without_evidence_fails(string answer)
    {
        var (result, _, _) = await RunAsync(answer);

        Assert.Null(result.Diagnosis);
        Assert.Equal("The answer had no diagnosis or no evidence.", result.Failure);
    }

    [Fact]
    public async Task The_saved_diagnosis_has_no_confidence_and_the_model_is_not_asked_for_one()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-run-{Guid.NewGuid():N}");
        try
        {
            var (result, recorder, model) = await RunAsync(Answer("ledger-api", "query-performance"));

            var folder = RunWriter.Write(root, Start, Models("first:4b", "second:8b"), Window, result, recorder);

            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "diagnosis.json")));
            Assert.Equal(["component", "category", "mechanism", "evidence"], saved.RootElement.EnumerateObject().Select(property => property.Name));
            var format = Assert.IsType<ChatResponseFormatJson>(model.Requests[^1].Options?.ResponseFormat).Schema!.Value;
            // The model has to give at least one piece of evidence.
            Assert.Equal(1, format.GetProperty("properties").GetProperty("evidence").GetProperty("minItems").GetInt32());
            var schema = format.ToString();
            Assert.Contains("no-fault", schema, StringComparison.Ordinal);
            Assert.DoesNotContain("confidence", schema, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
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
            Assert.Contains("\"analyst\": \"qwen3:8b\"", record, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // An answer with one quote, which by default is in the scripted query's output.
    private static string Answer(string component, string category, string quote = "/entries/{entryId:guid}/settle") => $$"""
        {
          "component": "{{component}}",
          "category": "{{category}}",
          "mechanism": "x",
          "evidence": [{ "callId": "Q1", "quote": "{{quote}}", "observation": "The settle route is listed." }]
        }
        """;

    private static bool AsksForFindings((IReadOnlyList<ChatMessage> Messages, ChatOptions? Options) request) =>
        request.Messages[^1].Text == InvestigatorPrompt.WriteFindings && request.Options?.Tools is null;

    private static (string? Model, object? ContextLength) ModelSettings(ChatOptions? options) =>
        (options?.ModelId, options?.AdditionalProperties?[OllamaOption.NumCtx.Name]);

    private static AgentOptions Models(string investigator, string analyst) => new()
    {
        Investigator = { Model = investigator },
        Analyst = { Model = analyst },
    };
}
