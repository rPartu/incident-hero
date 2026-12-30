using System.Text.Json;
using IncidentHero.Agent.Analysis;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Tests.Unit;

public sealed class ConsoleReportTests
{
    [Fact]
    public void A_diagnosis_is_shown_with_what_was_replaced_and_invented()
    {
        var diagnosis = new Diagnosis("none", Category.NoFault, "All requests succeed.", [new("Q1", "up", "It is up.")]);
        var result = new RunResult(diagnosis, null, null, "", [new("Q1", "up", "quote not found")], new(1, 2), new(3, 4), TimeSpan.FromSeconds(150.7))
        {
            ReplacedComponent = "settlement-worker",
        };

        Assert.Equal(
            $"""

            1 queries, 1 failed, in 151 s. 1 more were refused, past the limit.
            {JsonSerializer.Serialize(diagnosis, RunWriter.Json)}
            The model named settlement-worker with no-fault, so the component was saved as none.
            Invented evidence: 1 (see run.json).
            Saved in runs/1

            """,
            Report(result), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void A_run_without_a_diagnosis_says_why()
    {
        Assert.Equal(
            """

            1 queries, 1 failed, in 5 s. 1 more were refused, past the limit.
            No diagnosis: Stopped with Ctrl+C.
            Saved in runs/1

            """,
            Report(RunResult.Stopped("Stopped with Ctrl+C.", TimeSpan.FromSeconds(5))), ignoreLineEndingDifferences: true);
    }

    private static string Report(RunResult result)
    {
        var recorder = new RunRecorder();
        recorder.Add(new ToolCall("Q1", "query_loki_logs", default, "error", "Q1 ...", 1));
        recorder.Add(new ToolCall("Q2", "query_loki_logs", default, "limit", "Q2 ...", 1));
        using var output = new StringWriter();
        ConsoleReport.Write(output, result, recorder, "runs/1");
        return output.ToString();
    }
}
