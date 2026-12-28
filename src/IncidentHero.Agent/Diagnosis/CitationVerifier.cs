using System.Text.RegularExpressions;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Diagnosis;

// Checks each piece of evidence against the run: its call must exist, and every line of its quote must
// appear in that call's output (whitespace collapsed, case ignored). Lines are checked one by one
// because models skip lines when they quote a table: that shortens the evidence, it doesn't invent any.
// This is what makes "no invented evidence" mechanical: a call ID alone would let the model attach any
// claim to any call.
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
        return QuotesOnly(output, evidence.Quote) ? null : "quote not found in the call's output";
    }

    private static bool QuotesOnly(string output, string quote)
    {
        var source = Normalise(output);
        return quote.Trim().Trim('"', '`')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .All(line => source.Contains(Normalise(line), StringComparison.Ordinal));
    }

    private static string Normalise(string text) => Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
