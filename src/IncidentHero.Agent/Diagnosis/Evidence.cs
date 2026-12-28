using System.ComponentModel;

namespace IncidentHero.Agent.Diagnosis;

// One observation behind a diagnosis. CitationVerifier checks it against the run.
public sealed record Evidence(
    [property: Description("The ID of the query call, such as Q3.")]
    string CallId,
    [property: Description("Text or a number copied exactly from that call's output.")]
    string Quote,
    [property: Description("What it shows, in one sentence.")]
    string Observation);
