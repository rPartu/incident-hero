using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Incident;

namespace IncidentHero.Agent.Runs;

// Saves a run under artifacts/runs/<yyyyMMdd-HHmmss>/ in this repo: ignored by git, and outside any
// scenario workspace. diagnosis.json is only written when the model gave a usable diagnosis.
public static class RunWriter
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write(string repoRoot, DateTimeOffset startedAt, AgentOptions options, IncidentWindow window, RunResult result, RunRecorder recorder)
    {
        var folder = Path.Combine(repoRoot, "artifacts", "runs", startedAt.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);

        if (result.Diagnosis is not null)
        {
            File.WriteAllText(Path.Combine(folder, "diagnosis.json"), JsonSerializer.Serialize(result.Diagnosis, Json));
        }
        if (result.RawAnswer is not null)
        {
            File.WriteAllText(Path.Combine(folder, "raw-answer.txt"), result.RawAnswer);
        }

        var calls = recorder.Calls;
        var record = new
        {
            models = new { investigator = options.Investigator.Model, answerer = options.Answerer.Model },
            startedAt,
            window = new { start = window.Start, end = window.End, baselineStart = window.BaselineStart },
            durationSeconds = Math.Round(result.Duration.TotalSeconds, 1),
            failure = result.Failure,
            tokens = new { investigation = result.InvestigationTokens, answer = result.AnswerTokens },
            toolCalls = calls.Count,
            failedCalls = calls.Where(call => call.Outcome == "error").GroupBy(call => call.Tool).ToDictionary(group => group.Key, group => group.Count()),
            largestOutputCharacters = calls.Count > 0 ? calls.Max(call => call.Output.Length) : 0,
            replacedComponent = result.ReplacedComponent,
            inventedEvidence = result.InventedEvidence,
            correction = result.Correction,
            findings = result.Findings,
            calls,
        };
        File.WriteAllText(Path.Combine(folder, "run.json"), JsonSerializer.Serialize(record, Json));
        return folder;
    }
}
