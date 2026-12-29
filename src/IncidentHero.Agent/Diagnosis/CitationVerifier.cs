using System.Text.RegularExpressions;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Diagnosis;

// Checks each piece of evidence against the run: its call must exist and have worked, and every line of
// its quote must appear in that call's output (whitespace collapsed, case ignored). Lines are checked
// one by one because a quote may have several separate pieces, one per line.
// This is what makes "no invented evidence" mechanical: a call ID alone would let the model attach any
// claim to any call.
public static partial class CitationVerifier
{
    // What a model adds after a copied piece, as if to finish the JSON.
    private const string AddedAtTheEnd = "]}\"`,.… ";

    public static IReadOnlyList<InventedEvidence> Find(IReadOnlyList<Evidence> evidence, RunRecorder recorder) =>
        [.. evidence
            .Select(piece => (piece, reason: Reason(piece, recorder)))
            .Where(item => item.reason is not null)
            .Select(item => new InventedEvidence(item.piece.CallId, item.piece.Quote, item.reason!, FoundIn(item.piece.Quote, recorder)))];

    private static string? FoundIn(string quote, RunRecorder recorder) => !SaysSomething(quote)
        ? null
        : recorder.Calls.FirstOrDefault(call => call.Outcome == "ok" && QuotesOnly(call.Output, quote))?.Id;

    private static string? Reason(Evidence evidence, RunRecorder recorder)
    {
        if (recorder.Find(evidence.CallId.Trim()) is not { } call)
        {
            return "no such call in this run";
        }
        // Its output is our own message or the backend's, and says nothing about the system.
        if (call.Outcome != "ok")
        {
            return call.Outcome == "limit" ? "the call was refused, so it has no result" : "the call failed, so it has no result";
        }
        if (!SaysSomething(evidence.Quote))
        {
            return "no quote";
        }
        return QuotesOnly(call.Output, evidence.Quote) ? null : "quote not found in the call's output";
    }

    // Not only punctuation.
    private static bool SaysSomething(string quote) => quote.Any(char.IsLetterOrDigit);

    private static bool QuotesOnly(string output, string quote)
    {
        var source = Normalise(output);
        return quote.Trim().TrimStart('"', '`')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .All(line => ContainsUpToItsEnd(source, Normalise(line)));
    }

    // The line, or the line without some of the closing brackets, quotes, commas or dots at its end.
    private static bool ContainsUpToItsEnd(string source, string line)
    {
        if (line.Length == 0 || Contains(source, line, wholeWord: false))
        {
            return true;
        }
        while (AddedAtTheEnd.Contains(line[^1], StringComparison.Ordinal))
        {
            line = line[..^1].TrimEnd();
            // The value itself is gone, or only its opening quote is left: "data":[] and "type":"" say
            // that there is none.
            if ((line.EndsWith('"') ? line[..^1] : line) is "" or [.., '[' or '{' or ':'])
            {
                return false;
            }
            // The model closed the piece here, so its last word must end here too: "pay" isn't payments-api.
            if (Contains(source, line, wholeWord: true))
            {
                return true;
            }
        }
        return false;
    }

    // A figure at either end of the line must be a whole figure in the output: 0.9 isn't in 0.95, nor
    // 13 in 13.5021, nor 9.3 in 9.3e-05, nor 5 in -5.
    private static bool Contains(string source, string line, bool wholeWord)
    {
        var before = IsPartOfFigure(line[0]) ? @"(?<!\d)(?<!\d\.)(?<!(^|\W|\de)-)" : "";
        var after = IsPartOfFigure(line[^1]) ? @"(?!\d|\.\d|e[-+]?\d)" : "";
        var end = wholeWord && char.IsLetterOrDigit(line[^1]) ? @"(?![\w-])" : "";
        return Regex.IsMatch(source, before + Regex.Escape(line) + after + end);
    }

    private static bool IsPartOfFigure(char character) => char.IsAsciiDigit(character) || character == '.';

    private static string Normalise(string text) => Whitespace().Replace(text.Trim(), " ").ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
