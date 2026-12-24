using ScenarioHarness;

namespace ScenarioHarness.Tests;

// Checks every scenario's patches still apply to the current code: the defect to this commit, and
// the reference fix on top of the defect. A change that edits code a defect patch touches fails
// here, naming the scenario, rather than the next time someone tries to run that scenario.
// It builds each scenario's workspace the same way `apply` does, in a temporary folder removed
// afterwards, so it needs only git, not the lab.
public sealed class ScenarioPatchTests
{
    private static readonly HarnessPaths Paths = new(ScenarioFolders.RepositoryRoot);

    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Defect_applies_to_the_current_code_and_the_fix_applies_on_top(string scenario)
    {
        var fixPatch = Path.Combine(Paths.ScenarioDirectory(scenario), "fix.patch");
        Assert.True(File.Exists(fixPatch), $"Scenario '{scenario}' has no fix.patch.");

        var workspace = Path.Combine(Path.GetTempPath(), $"incident-hero-patch-check-{Guid.NewGuid():N}");
        try
        {
            // Build applies the defect, and fails naming the scenario if it no longer applies.
            new Workspace(Paths, ScenarioFolders.UnusedLab).Build(scenario, workspace);

            var check = Git.Run(workspace, "apply", "--check", fixPatch);
            Assert.True(check.Succeeded,
                $"Scenario '{scenario}': fix.patch no longer applies on top of defect.patch. " +
                $"Regenerate it as described in the scenario's answer key. git said: {check.Message}");
        }
        finally
        {
            Workspace.Remove(workspace);
        }
    }
}
