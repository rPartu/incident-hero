using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using IncidentHero.Agent.Agents.Prompts;

namespace IncidentHero.Agent.Diagnosis;

// One observation behind a diagnosis. CitationVerifier checks it against the run. The pattern and the
// length are part of the schema, so Ollama only lets the model write IDs like Q3 (not the framework's
// own call IDs, which it also sees) and short quotes.
public sealed record Evidence(
    [property: Description("The ID at the start of the query result, such as Q3."), RegularExpression("^Q[0-9]+$")]
    string CallId,
    [property: Description("The text that shows it. " + AnswererPrompt.QuoteRule), MaxLength(200)]
    string Quote,
    [property: Description("What it shows, in one sentence.")]
    string Observation);
