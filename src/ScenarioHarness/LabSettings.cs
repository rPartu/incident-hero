namespace ScenarioHarness;

// What the harness needs to know about the lab it acts on. Tests pass their own, so they never touch
// a dev lab that is running on the same machine.
public sealed record LabSettings(string LedgerVolume, string BrokerLabel)
{
    // LedgerVolume is the Docker volume that holds the dev lab's ledger database: the name given to
    // WithDataVolume in AppHost.cs. BrokerLabel is the Docker label on the dev lab's RabbitMQ
    // container, as key=value: the label AppHost.cs passes to WithContainerRuntimeArgs. A test checks
    // both match.
    public static readonly LabSettings Default = new("incident-hero-ledgerdb-data", "incident-hero.lab=dev");
}
