namespace IncidentHero.Agent.Agents.Analyst;

// What the analyst is told, on top of everything the investigation saw. The descriptions in Diagnosis and
// Evidence reach it too, as part of the JSON schema it fills in.
public static class AnalystPrompt
{
    public const string Request = "Now give your diagnosis: the component, the category from the list, the mechanism and the evidence, each piece citing a call ID and quoting its output. First judge the incident window on its own. If requests fail or take seconds, or errors repeat, there is a fault: name its component and category, even if the baseline shows the same, because then it started before the baseline. Only if requests succeed, at normal latency and without repeated errors, the component is none and the category is no-fault, and the evidence is the results that show the system is healthy. For each quote: " + QuoteRule;

    // How to quote, wherever a model is told: here, in the investigator's instructions and in Evidence's
    // schema. Results are one long line of JSON, so a quote is a piece of a line. CitationVerifier checks
    // each line of the quote on its own.
    public const string QuoteRule = "Copy one short unbroken piece of the output, character for character: one field and its value, such as \"totalLinesScanned\":1234, not a whole object, and never more than 200 characters. Don't reword it, don't leave anything out of the middle or write \"...\", don't add brackets or quotes to close it, don't round or shorten a number, and don't join separate pieces: put each on its own line. Never cite a call that answered ERROR or LIMIT: it has no result, so it shows nothing.";
}
