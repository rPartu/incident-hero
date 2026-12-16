using ScenarioHarness;

namespace IncidentHero.Tests;

// Checks every scenario's patches still apply to the current code: the defect to this commit, and
// the reference fix on top of the defect. A change that edits code a defect patch touches fails
// here, naming the scenario, rather than the next time someone tries to run that scenario.
// It needs only git, not the lab. Each scenario gets its own temporary worktree, removed afterwards.
public sealed class ScenarioPatchTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    public static TheoryData<string> Scenarios()
    {
        var scenarios = new TheoryData<string>();
        foreach (var folder in Directory.GetDirectories(Path.Combine(RepositoryRoot, "scenarios")).Order())
        {
            scenarios.Add(Path.GetFileName(folder));
        }

        return scenarios;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Defect_applies_to_the_current_code_and_the_fix_applies_on_top(string scenario)
    {
        var defectPatch = Path.Combine(RepositoryRoot, "scenarios", scenario, "defect.patch");
        var fixPatch = Path.Combine(RepositoryRoot, "scenarios", scenario, "fix.patch");
        Assert.True(File.Exists(defectPatch), $"Scenario '{scenario}' has no defect.patch.");
        Assert.True(File.Exists(fixPatch), $"Scenario '{scenario}' has no fix.patch.");

        var worktree = Path.Combine(Path.GetTempPath(), $"incident-hero-patch-check-{Guid.NewGuid():N}");
        var added = Git.Run(RepositoryRoot, "worktree", "add", "--detach", worktree, "HEAD");
        Assert.True(added.Succeeded, $"Could not create a worktree to check scenario '{scenario}': {added.Output}");
        try
        {
            ApplyPatch(worktree, defectPatch, $"Scenario '{scenario}': defect.patch no longer applies to the current code");
            ApplyPatch(worktree, fixPatch, $"Scenario '{scenario}': fix.patch no longer applies on top of defect.patch");
        }
        finally
        {
            Git.Run(RepositoryRoot, "worktree", "remove", "--force", worktree);
        }
    }

    private static void ApplyPatch(string worktree, string patch, string failureMessage)
    {
        var check = Git.Run(worktree, "apply", "--check", patch);
        Assert.True(check.Succeeded, $"{failureMessage}. Regenerate it as described in the scenario's runbook. git said: {check.Output}");

        var applied = Git.Run(worktree, "apply", patch);
        Assert.True(applied.Succeeded, $"{failureMessage}. git said: {applied.Output}");
    }

    private static string FindRepositoryRoot()
    {
        var result = Git.Run(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        return result.Succeeded
            ? result.Output
            : throw new InvalidOperationException($"The tests must run inside the repository: {result.Output}");
    }
}
