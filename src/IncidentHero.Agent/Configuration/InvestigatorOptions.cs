namespace IncidentHero.Agent.Configuration;

public sealed class InvestigatorOptions : ModelOptions
{
    // How many queries the agent may send in one investigation, rejected ones included.
    public int MaxToolCalls { get; set; } = 15;
}
