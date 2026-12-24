using ScenarioHarness;

namespace ScenarioHarness.Tests;

// The repository's scenario folders, for tests that check every scenario. Found with git, so the
// tests run from any directory inside the repository.
internal static class ScenarioFolders
{
    public static readonly string RepositoryRoot = FindRepositoryRoot();

    // For tests that build workspaces but never reset: a lab no one runs, so nothing can reach the
    // dev lab's data.
    public static readonly LabSettings UnusedLab = new($"incident-hero-test-{Guid.NewGuid():N}", $"incident-hero.test={Guid.NewGuid():N}");

    public static TheoryData<string> All()
    {
        var scenarios = new TheoryData<string>();
        foreach (var folder in Directory.GetDirectories(Path.Combine(RepositoryRoot, "scenarios")).Order())
        {
            scenarios.Add(Path.GetFileName(folder));
        }

        return scenarios;
    }

    private static string FindRepositoryRoot()
    {
        var result = Git.Run(AppContext.BaseDirectory, "rev-parse", "--show-toplevel");
        return result.Succeeded
            ? result.Output
            : throw new InvalidOperationException($"The tests must run inside the repository: {result.Message}");
    }
}
