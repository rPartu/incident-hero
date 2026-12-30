namespace IncidentHero.Agent.Analysis;

// The model's answer after Diagnosis.Check: a diagnosis that can be graded, or why there is none.
public sealed record CheckedDiagnosis(Diagnosis? Diagnosis, string? Failure)
{
    // The component the model named in a no-fault answer, if it wasn't none. The diagnosis has none.
    public string? ReplacedComponent { get; init; }
}
