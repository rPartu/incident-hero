namespace ScenarioHarness.Tests;

// The harness finds and wipes the dev lab's ledger data by its volume name, and finds its broker by
// a container label, both of which AppHost.cs sets. If they drift apart, the triggers can't find
// the lab's containers and reset silently leaves the ledger data.
public sealed class LabSettingsTests
{
    [Fact]
    public void The_ledger_volume_is_the_one_the_AppHost_mounts()
    {
        var appHost = File.ReadAllText(Path.Combine(ScenarioFolders.RepositoryRoot, "src", "IncidentHero.AppHost", "AppHost.cs"));

        var expected = $"WithDataVolume(\"{LabSettings.Default.LedgerVolume}\")";
        Assert.True(appHost.Contains(expected, StringComparison.Ordinal),
            $"AppHost.cs doesn't contain {expected}. Update LabSettings.Default to the volume the AppHost mounts.");
    }

    [Fact]
    public void The_broker_label_is_the_one_the_AppHost_sets()
    {
        var appHost = File.ReadAllText(Path.Combine(ScenarioFolders.RepositoryRoot, "src", "IncidentHero.AppHost", "AppHost.cs"));

        var expected = $"WithContainerRuntimeArgs(\"--label\", \"{LabSettings.Default.BrokerLabel}\")";
        Assert.True(appHost.Contains(expected, StringComparison.Ordinal),
            $"AppHost.cs doesn't contain {expected}. Update LabSettings.Default to the label the AppHost sets.");
    }
}
