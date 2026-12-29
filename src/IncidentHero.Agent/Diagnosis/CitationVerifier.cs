using System.Text.RegularExpressions;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Diagnosis;

// Checks each piece of evidence against the run: its call must exist, and every line of its quote must
// appear in that call's output (whitespace collapsed, case ignored). Lines are checked one by one
// because a quote may have several separate pieces, one per line.
// This is what makes "no invented evidence" mechanical: a call ID alone would let the model attach any
// claim to any call.
public static partial class CitationVerifier
{
    public static IReadOnlyList<InventedEvidence> Find(IReadOnlyList<Evidence> evidence, RunRecorder recorder) =>
        [.. evidence
            .Select(piece => (piece, reason: Reason(piece, recorder)))
            .Where(item => item.reason is not null)
            .Select(item => new InventedEvidence(item.piece.CallId, item.piece.Quote, item.reason!, FoundIn(item.piece.Quote, recorder)))];

    private static string? FoundIn(string quote, RunRecorder recorder) => string.IsNullOrWhiteSpace(quote)
        ? null
        : recorder.Calls.FirstOrDefault(call => QuotesOnly(call.Output, quote))?.Id;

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
            .All(line => Contains(source, Normalise(line)));
    }

    // A figure at either end of the line must be a whole figure in the output: 0.9 isn't in 0.95, nor
    // 13 in 13.5021, nor 9.3 in 9.3e-05.
    private static bool Contains(string source, string line)
    {
        if (line.Length == 0)
        {
            return true;
        }
        var before = IsPartOfFigure(line[0]) ? @"(?<!\d)(?<!\d\.)" : "";
        var after = IsPartOfFigure(line[^1]) ? @"(?!\d|\.\d|e[-+]?\d)" : "";
        return Regex.IsMatch(source, before + Regex.Escape(line) + after);
    }

    private static bool IsPartOfFigure(char character) => char.IsAsciiDigit(character) || character == '.';

    private static string Normalise(string text) => Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
