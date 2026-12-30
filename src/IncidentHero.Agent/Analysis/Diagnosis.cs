using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace IncidentHero.Agent.Analysis;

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

    // The rules the schema can't express.
    public CheckedDiagnosis Check()
    {
        // Null when the model left it out.
        if (Evidence is not { Count: > 0 })
        {
            return new(null, "The answer had no diagnosis or no evidence.");
        }
        var isNone = string.Equals(Component, NoComponent, StringComparison.OrdinalIgnoreCase);
        if (Category == Category.NoFault)
        {
            // Nothing is at fault, so a component named here, usually the last one looked at, says
            // nothing. The run record keeps it.
            return new(this with { Component = NoComponent }, null) { ReplacedComponent = isNone ? null : Component };
        }
        // Without a component, it says that something is wrong but not where, so it can't be graded.
        return isNone
            ? new(null, $"The answer has the category {Category} but names the component '{Component}'.")
            : new(this, null);
    }
}
