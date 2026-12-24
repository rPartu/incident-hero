namespace ScenarioHarness;

// What the harness needs to know about the lab it acts on. Tests pass their own, so they never touch
// a dev lab that is running on the same machine.
public sealed record LabSettings(string LedgerVolume)
{
    // LedgerVolume is the Docker volume that holds the dev lab's ledger database: the name given to
    // WithDataVolume in AppHost.cs. A test checks the two match.
    public static readonly LabSettings Default = new("incident-hero-ledgerdb-data");
}
