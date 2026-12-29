using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace IncidentHero.Agent.Diagnosis;

// The agent's answer. Its JSON schema is what the model is asked to fill in, so the descriptions here
// are instructions to the model too.
public sealed record Diagnosis(
    [property: Description("The one component at fault: a lab service such as payments-api, or a dependency seen from a service, such as the payment provider, the database or the broker. Write none when nothing is at fault.")]
    string Component,
    [property: Description("The category of fault, from the list.")]
    Category Category,
    [property: Description("In one or two sentences, how the fault produces what the telemetry shows.")]
    string Mechanism,
    [property: Description("The observations the diagnosis rests on, each citing the query call it comes from."), MinLength(1)]
    IReadOnlyList<Evidence> Evidence)
{
    // The component of a no-fault diagnosis.
    public const string NoComponent = "none";
}
