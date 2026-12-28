using System.Text.RegularExpressions;

namespace IncidentHero.Agent.Diagnosis;

public sealed record InventedEvidence(string CallId, string Quote, string Reason);

// Checks each piece of evidence against the run: its call must exist, and its quote must appear in
// that call's output (whitespace collapsed, case ignored). This is what makes "no invented evidence"
// mechanical: a call ID alone would let the model attach any claim to any call.
public static partial class CitationVerifier
{
    public static IReadOnlyList<InventedEvidence> Find(Diagnosis diagnosis, RunRecorder recorder) =>
        [.. diagnosis.Evidence
            .Select(evidence => (evidence, reason: Reason(evidence, recorder)))
            .Where(item => item.reason is not null)
            .Select(item => new InventedEvidence(item.evidence.CallId, item.evidence.Quote, item.reason!))];

    private static string? Reason(Evidence evidence, RunRecorder recorder)
    {
        var output = recorder.OutputOf(evidence.CallId.Trim());
        if (output is null)
        {
            return "no such call in this run";
        }
        if (string.IsNullOrWhiteSpace(evidence.Quote))
        {
            return "no quote";
        }
        return Normalise(output).Contains(Normalise(evidence.Quote.Trim().Trim('"', '`')), StringComparison.Ordinal) ? null : "quote not found in the call's output";
    }

    private static string Normalise(string text) => Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
