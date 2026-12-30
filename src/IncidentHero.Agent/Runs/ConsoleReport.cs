using System.Text.Json;

namespace IncidentHero.Agent.Runs;

// Shows how a run ended. RunWriter saves the same run in full.
public static class ConsoleReport
{
    public static void Write(TextWriter output, RunResult result, RunRecorder recorder, string folder)
    {
        var failed = recorder.Calls.Count(call => call.Outcome == "error");
        var pastLimit = recorder.Calls.Count(call => call.Outcome == "limit");
        output.WriteLine();
        output.WriteLine($"{recorder.Calls.Count - pastLimit} queries, {failed} failed, in {result.Duration.TotalSeconds:0} s. {pastLimit} more were refused, past the limit.");

        if (result.Diagnosis is null)
        {
            output.WriteLine($"No diagnosis: {result.Failure}");
        }
        else
        {
            output.WriteLine(JsonSerializer.Serialize(result.Diagnosis, RunWriter.Json));
        }
        if (result.ReplacedComponent is not null)
        {
            output.WriteLine($"The model named {result.ReplacedComponent} with no-fault, so the component was saved as none.");
        }
        if (result.InventedEvidence.Count > 0)
        {
            output.WriteLine($"Invented evidence: {result.InventedEvidence.Count} (see run.json).");
        }
        output.WriteLine($"Saved in {folder}");
    }
}
