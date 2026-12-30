using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace IncidentHero.Agent.Diagnosis;

// One observation behind a diagnosis. CitationVerifier checks it against the run. The pattern and the
// length are part of the schema, so Ollama only lets the model write IDs like Q3 (not the framework's
// own call IDs, which it also sees) and short quotes.
public sealed record Evidence(
    [property: Description("The ID at the start of the query result, such as Q3."), RegularExpression("^Q[0-9]+$")]
    string CallId,
    [property: Description("The text that shows it. " + Evidence.QuoteRule), MaxLength(200)]
    string Quote,
    [property: Description("What it shows, in one sentence.")]
    string Observation)
{
    // How to quote, wherever the model is told: here, in the instructions and when it is asked to answer.
    // Results are one long line of JSON, so a quote is a piece of a line. CitationVerifier checks each
    // line of the quote on its own.
    public const string QuoteRule = "Copy one short unbroken piece of the output, character for character: one field and its value, such as \"totalLinesScanned\":1234, not a whole object, and never more than 200 characters. Don't reword it, don't leave anything out of the middle or write \"...\", don't round or shorten a number, and don't join separate pieces: put each on its own line. Never cite a call that answered ERROR or LIMIT: it has no result, so it shows nothing.";
}
