using ScenarioHarness;
using ScenarioHarness.Triggers;

namespace ScenarioHarness.Tests;

// Uses a volume name no lab has, so it never reaches a dev lab running on the same machine. Passes
// with or without Docker: either way no container uses that volume.
public sealed class PostgresTriggerTests : IDisposable
{
    private readonly string _sqlFile = Path.Combine(Directory.CreateTempSubdirectory("incident-hero-sql-").FullName, "seed.sql");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_sqlFile)!, recursive: true);

    [Fact]
    public async Task Says_to_start_the_lab_when_no_container_uses_the_ledger_volume()
    {
        File.WriteAllText(_sqlFile, "SELECT 1;");
        var trigger = new PostgresTrigger(LabSettings.Default with { LedgerVolume = $"incident-hero-test-{Guid.NewGuid():N}" });

        var error = await Assert.ThrowsAsync<HarnessException>(() => trigger.TriggerAsync(_sqlFile, TestContext.Current.CancellationToken));
        Assert.Contains("The lab isn't running", error.Message);
    }
}
