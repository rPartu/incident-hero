using ScenarioHarness;

namespace ScenarioHarness.Tests;

// Checks that reset removes the workspace and the lab's ledger volume. Each test uses a volume name no
// lab has, and a workspace under a temporary folder, so it never touches the dev lab. They need
// Docker, and are skipped without it. Refusing while a container uses the volume is checked by hand:
// it needs a container.
public sealed class ResetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("incident-hero-reset-").FullName;
    private readonly LabSettings _lab = LabSettings.Default with { LedgerVolume = $"incident-hero-test-{Guid.NewGuid():N}" };

    public void Dispose()
    {
        Docker.Run(["volume", "rm", "--force", _lab.LedgerVolume]);
        Directory.Delete(_root, recursive: true);
    }

    // The workspace is beside the repo root, so the root is a folder inside the temporary one.
    private HarnessPaths Paths => new(Path.Combine(_root, "repo"));

    [Fact]
    public void Removes_the_workspace_and_the_ledger_volume()
    {
        SkipWithoutDocker();
        Directory.CreateDirectory(Path.Combine(Paths.Workspace, "src"));
        Assert.True(Docker.Run(["volume", "create", _lab.LedgerVolume]).Succeeded);

        new Workspace(Paths, _lab).Reset();

        Assert.False(Directory.Exists(Paths.Workspace));
        Assert.False(Docker.Run(["volume", "inspect", _lab.LedgerVolume]).Succeeded, "The volume is still there.");
    }

    [Fact]
    public void Succeeds_when_there_is_no_ledger_volume()
    {
        SkipWithoutDocker();
        Directory.CreateDirectory(Paths.Workspace);

        new Workspace(Paths, _lab).Reset();

        Assert.False(Directory.Exists(Paths.Workspace));
    }

    private static void SkipWithoutDocker() =>
        Assert.SkipWhen(Docker.ContainersUsing("incident-hero-docker-check", includeStopped: true) is null, "Docker can't be reached.");
}
