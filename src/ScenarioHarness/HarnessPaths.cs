namespace ScenarioHarness;

// Where the harness finds the scenarios and puts the workspace, all from the repository root.
public sealed record HarnessPaths(string RepoRoot)
{
    public string ScenariosDirectory => Path.Combine(RepoRoot, "scenarios");

    // Beside the repo rather than inside it, so the main checkout never changes. The name doesn't say
    // which scenario is applied.
    public string Workspace => Path.GetFullPath(Path.Combine(RepoRoot, "..", "incident-hero-workspace"));

    // A scenario is named by its folder, so a name that is a path would point outside scenarios/.
    public string ScenarioDirectory(string scenario) =>
        scenario is "" or "." or ".." || scenario.IndexOfAny(['/', '\\']) >= 0
            ? throw new HarnessException($"'{scenario}' isn't a scenario name: use the name of a folder in scenarios/.")
            : Path.Combine(ScenariosDirectory, scenario);
}
