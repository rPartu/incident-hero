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

    private static async Task<(RunResult Result, RunRecorder Recorder, ScriptedChatClient Model)> RunAsync(string answer, string? correction = null, Exception? failure = null)
    {
        List<ChatResponse> script =
        [
            ScriptedChatClient.ToolCall("query_prometheus", new() { ["expr"] = "sum by (service_name) (rate(http_server_request_duration_seconds_count[1m]))" }),
            ScriptedChatClient.Text("ledger-api's settle route answers 200 at 20/s (Q1)."),
            ScriptedChatClient.Text(answer),
        ];
        if (correction is not null)
        {
            script.Add(ScriptedChatClient.Text(correction));
        }
        // A request past the end of the script fails the test, unless a failure is part of it.
        var model = new ScriptedChatClient([.. script]) { FailureAtTheEnd = failure };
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
              ]
            }
            """, correction: Evidence("/entries/{entryId:guid}/settle"));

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
        var (messages, options) = model.Requests[2];
        Assert.Null(options?.Tools);
        Assert.Equal(("second:8b", 2000), ModelSettings(options));
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Contains(messages, message => message.Contents.OfType<FunctionResultContent>().Any());
        Assert.Equal(Instructions.AnswerRequest, messages[^1].Text);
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
        Assert.Null(result.Correction);
        Assert.Null(result.ReplacedComponent);
    }

    [Fact]
    public async Task A_component_named_with_no_fault_is_saved_as_none_and_kept_in_the_run_record()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-run-{Guid.NewGuid():N}");
        try
        {
            // The evidence is still checked, and corrected.
            var (result, recorder, _) = await RunAsync(Answer("settlement-worker", "no-fault", "p95 4.2 s"), Evidence("/entries/{entryId:guid}/settle"));

            var folder = RunWriter.Write(root, Start, Models("first:4b", "second:8b"), Window, result, recorder);

            Assert.Null(result.Failure);
            Assert.Single(result.InventedEvidence);
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "diagnosis.json")));
            Assert.Equal("none", saved.RootElement.GetProperty("component").GetString());
            Assert.Equal("no-fault", saved.RootElement.GetProperty("category").GetString());
            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "run.json")));
            Assert.Equal("settlement-worker", record.RootElement.GetProperty("replacedComponent").GetString());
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

    [Fact]
    public async Task An_answer_without_evidence_fails()
    {
        var (result, _, _) = await RunAsync("""{ "component": "none", "category": "no-fault", "mechanism": "x", "evidence": [] }""");

        Assert.Null(result.Diagnosis);
        Assert.Equal("The answer had no diagnosis or no evidence.", result.Failure);
    }

    [Fact]
    public async Task A_reworded_quote_is_corrected_and_only_the_evidence_changes()
    {
        var answer = Answer("ledger-api", "query-performance", "settle ... status 200");
        // The correction also tries to change the diagnosis.
        var correction = """{ "component": "payments-api", "category": "no-fault", "evidence": [{ "callId": "Q1", "quote": "\"status\":\"200\"", "observation": "It answers 200." }] }""";

        var (result, recorder, model) = await RunAsync(answer, correction);

        Assert.Equal(("ledger-api", Category.QueryPerformance, "x"), (result.Diagnosis!.Component, result.Diagnosis.Category, result.Diagnosis.Mechanism));
        Assert.Equal("\"status\":\"200\"", Assert.Single(result.Diagnosis.Evidence).Quote);
        Assert.Equal("settle ... status 200", Assert.Single(result.InventedEvidence).Quote);
        Assert.Equal("settle ... status 200", Assert.Single(result.Correction!.FirstEvidence).Quote);
        Assert.Empty(result.Correction.StillInvented);
        Assert.Null(result.Correction.Failure);
        Assert.Equal(200, result.Correction.Tokens.Input);

        // The request stands on its own: what was flagged, why, and the output it cites.
        var request = Assert.Single(model.Requests[^1].Messages).Text;
        Assert.Contains("- Q1, \"settle ... status 200\": quote not found in the call's output", request, StringComparison.Ordinal);
        Assert.Contains(Assert.Single(recorder.Calls).Output, request, StringComparison.Ordinal);
        Assert.Contains(Diagnosis.Evidence.QuoteRule, request, StringComparison.Ordinal);

        // Only the correction turns the model's thinking off, and it keeps the answerer's other settings.
        Assert.Equal(ReasoningEffort.None, model.Requests[^1].Options?.Reasoning?.Effort);
        Assert.All(model.Requests.SkipLast(1), other => Assert.Null(other.Options?.Reasoning));
        Assert.Equal(ModelSettings(model.Requests[^2].Options), ModelSettings(model.Requests[^1].Options));
        Assert.Equal(model.Requests[^2].Options?.MaxOutputTokens, model.Requests[^1].Options?.MaxOutputTokens);
    }

    [Fact]
    public async Task The_correction_shows_each_output_once_and_names_the_right_call()
    {
        const string answer = """
            {
              "component": "ledger-api", "category": "query-performance", "mechanism": "x",
              "evidence": [
                { "callId": "Q1", "quote": "p95 4.2 s", "observation": "Made up." },
                { "callId": "Q9", "quote": "/entries/{entryId:guid}/settle", "observation": "Wrong call." }
              ]
            }
            """;

        var (_, recorder, model) = await RunAsync(answer, Evidence("/entries/{entryId:guid}/settle"));

        var request = model.Requests[^1].Messages[0].Text;
        Assert.Contains("no such call in this run; it is in Q1's output, so cite that call", request, StringComparison.Ordinal);
        Assert.Equal(2, request.Split(recorder.Calls[0].Output).Length);
    }

    [Fact]
    public void The_correction_leaves_out_the_output_of_a_call_without_a_result()
    {
        var recorder = new RunRecorder();
        recorder.Add(new ToolCall("Q1", "query_prometheus", default, "ok", "Q1 query_prometheus\n{\"data\":[]}", 5));
        recorder.Add(new ToolCall("Q2", "search_tempo_traces", default, "limit", "Q2 search_tempo_traces\nLIMIT: no more queries.", 0));
        Evidence[] evidence = [new("Q1", "p95 4.2 s", "x"), new("Q2", "no slow traces", "x")];

        var request = Instructions.Correction(evidence, CitationVerifier.Find(evidence, recorder), recorder);

        Assert.Contains("Q1 query_prometheus", request, StringComparison.Ordinal);
        Assert.Contains("- Q2, \"no slow traces\": the call was refused, so it has no result", request, StringComparison.Ordinal);
        Assert.DoesNotContain("LIMIT: no more queries.", request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quote_still_invented_after_the_correction_is_recorded_both_times()
    {
        var (result, _, _) = await RunAsync(Answer("ledger-api", "query-performance", "p95 4.2 s"), Evidence("p95 5 s"));

        Assert.Equal("p95 4.2 s", Assert.Single(result.InventedEvidence).Quote);
        Assert.Equal("p95 5 s", Assert.Single(result.Correction!.StillInvented).Quote);
    }

    [Theory]
    [InlineData("not json", "The correction couldn't be read as evidence")]
    [InlineData("""{ "evidence": [] }""", "The correction had no evidence.")]
    [InlineData(null, "The model server failed: Ollama is gone")]
    public async Task A_correction_that_cannot_be_used_leaves_the_first_answer(string? correction, string reason)
    {
        var failure = correction is null ? new HttpRequestException("Ollama is gone") : null;

        var (result, _, _) = await RunAsync(Answer("ledger-api", "query-performance", "p95 4.2 s"), correction, failure);

        Assert.Null(result.Failure);
        Assert.Equal("p95 4.2 s", Assert.Single(result.Diagnosis!.Evidence).Quote);
        Assert.StartsWith(reason, result.Correction!.Failure, StringComparison.Ordinal);
        Assert.Equal(result.InventedEvidence, result.Correction.StillInvented);
    }

    [Theory]
    [InlineData("/entries/{entryId:guid}/settle", false)]
    [InlineData("p95 4.2 s", true)]
    public async Task The_run_record_has_the_first_check_and_a_correction_only_if_one_was_asked_for(string quote, bool corrected)
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-run-{Guid.NewGuid():N}");
        try
        {
            var (result, recorder, _) = await RunAsync(Answer("ledger-api", "query-performance", quote), corrected ? Evidence("/entries/{entryId:guid}/settle") : null);

            var folder = RunWriter.Write(root, Start, Models("first:4b", "second:8b"), Window, result, recorder);

            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "run.json")));
            Assert.Equal(corrected ? 1 : 0, record.RootElement.GetProperty("inventedEvidence").GetArrayLength());
            Assert.Equal(corrected, record.RootElement.TryGetProperty("correction", out var correction));
            if (corrected)
            {
                Assert.Equal(quote, correction.GetProperty("firstEvidence")[0].GetProperty("quote").GetString());
                Assert.Equal(0, correction.GetProperty("stillInvented").GetArrayLength());
                Assert.Equal(200, correction.GetProperty("tokens").GetProperty("input").GetInt64());
            }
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
            var failed = new RunResult(null, "The answer couldn't be read as a diagnosis.", "not json", "findings", [], null, new(1, 2), new(3, 4), TimeSpan.FromSeconds(5));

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

    private static string Evidence(string quote) => $$"""{ "evidence": [{ "callId": "Q1", "quote": "{{quote}}", "observation": "x" }] }""";

    // An answer with one quote, which by default is in the scripted query's output.
    private static string Answer(string component, string category, string quote = "/entries/{entryId:guid}/settle") => $$"""
        {
          "component": "{{component}}",
          "category": "{{category}}",
          "mechanism": "x",
          "evidence": [{ "callId": "Q1", "quote": "{{quote}}", "observation": "The settle route is listed." }]
        }
        """;

    private static (string? Model, object? ContextLength) ModelSettings(ChatOptions? options) =>
        (options?.ModelId, options?.AdditionalProperties?[OllamaOption.NumCtx.Name]);

    private static AgentOptions Models(string investigator, string answerer) => new()
    {
        Investigator = { Model = investigator },
        Answerer = { Model = answerer },
    };
}
