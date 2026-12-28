using ScenarioHarness;

namespace ScenarioHarness.Tests;

// Checks the workspace an investigator gets gives no answer away: no answer-key files, nothing that
// names a scenario, and no history that shows the defect. Each scenario's workspace is built the
// same way `apply` does, from the last commit (so uncommitted edits aren't checked), in a temporary
// folder removed afterwards. It also checks the runbooks in runbooks/, which an investigator reads.
public sealed class WorkspaceLeakTests
{
    private static readonly HarnessPaths Paths = new(ScenarioFolders.RepositoryRoot);

    // Paths that must never be in a workspace. Kept here rather than taken from the workspace
    // builder, so a path wrongly added to the builder's list fails this test.
    private static readonly string[] ForbiddenPaths =
    [
        "scenarios",
        "openspec",
        "runbooks",
        "README.md",
        ".github",
        "src/ScenarioHarness",
        "src/IncidentHero.Agent",
        "tests/IncidentHero.Agent.Tests",
        "tests/ScenarioHarness.Tests",
        "tests/Scenarios.RegressionTests",
    ];

    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Workspace_has_no_file_from_a_forbidden_path(string scenario)
    {
        var leaks = InWorkspace(scenario, workspace =>
            from file in FilesOutsideGit(workspace)
            from forbidden in ForbiddenPaths
            where file == forbidden || file.StartsWith(forbidden + "/", StringComparison.Ordinal)
            select $"{file} (under {forbidden})");

        Assert.True(leaks.Count == 0, $"The workspace for '{scenario}' has files it must not:\n{string.Join("\n", leaks)}");
    }

    // The solution file is copied whole and then trimmed to the projects the workspace has, so the
    // incident agent's projects must not be listed either.
    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Workspace_solution_lists_no_agent_project(string scenario)
    {
        var leaks = InWorkspace(scenario, workspace =>
            File.ReadAllLines(Path.Combine(workspace, "IncidentHero.slnx"))
                .Where(line => line.Contains("IncidentHero.Agent", StringComparison.Ordinal))
                .Select(line => $"IncidentHero.slnx lists {line.Trim()}"));

        Assert.True(leaks.Count == 0, $"The workspace for '{scenario}' lists the agent:\n{string.Join("\n", leaks)}");
    }

    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Workspace_files_name_no_scenario_and_hold_no_canary(string scenario)
    {
        var leaks = InWorkspace(scenario, workspace =>
            from file in FilesOutsideGit(workspace)
            let text = File.ReadAllText(Path.Combine(workspace, file))
            from word in GiveawayWords()
            where text.Contains(word, StringComparison.OrdinalIgnoreCase)
            select $"{file} contains '{word}'");

        Assert.True(leaks.Count == 0, $"The workspace for '{scenario}' gives the scenario away:\n{string.Join("\n", leaks)}");
    }

    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Workspace_history_is_one_commit_that_names_no_scenario(string scenario)
    {
        var leaks = InWorkspace(scenario, workspace =>
        {
            var problems = new List<string>();
            var count = Git.Run(workspace, "rev-list", "--count", "HEAD");
            if (count.Output != "1")
            {
                problems.Add($"history has {count.Output} commits, not 1");
            }

            var commit = Git.Run(workspace, "log", "--format=%an%n%ae%n%B").Output;
            problems.AddRange(
                from word in GiveawayWords()
                where commit.Contains(word, StringComparison.OrdinalIgnoreCase)
                select $"the commit's author or message contains '{word}'");
            return problems;
        });

        Assert.True(leaks.Count == 0, $"The workspace for '{scenario}' gives the scenario away:\n{string.Join("\n", leaks)}");
    }

    // The runbooks in runbooks/ are for the investigator, so they must give no scenario's answer
    // away either. They may say "scenario" in passing, but not name one or quote an answer key.
    [Fact]
    public void Runbooks_name_no_scenario_and_hold_no_canary()
    {
        var runbooks = Path.Combine(Paths.RepoRoot, "runbooks");
        string[] giveaways = ["ANSWER-KEY-CANARY", .. ScenarioFolders.All().Select(row => (string)row.Data)];
        var leaks =
            from file in Directory.EnumerateFiles(runbooks, "*", SearchOption.AllDirectories).Order()
            let text = File.ReadAllText(file)
            from word in giveaways
            where text.Contains(word, StringComparison.OrdinalIgnoreCase)
            select $"{Path.GetRelativePath(Paths.RepoRoot, file)} contains '{word}'";
        var found = leaks.ToList();

        Assert.True(found.Count == 0, $"The runbooks give a scenario away:\n{string.Join("\n", found)}");
    }

    // The canary prefix that marks every answer-key file, the word "scenario", and every scenario's
    // folder name. Matched in any letter case.
    private static IEnumerable<string> GiveawayWords() =>
        ["ANSWER-KEY-CANARY", "scenario", .. ScenarioFolders.All().Select(row => (string)row.Data)];

    // Builds the scenario's workspace in a temporary folder, runs the check on it, and removes it.
    private static List<string> InWorkspace(string scenario, Func<string, IEnumerable<string>> check)
    {
        var workspace = Path.Combine(Path.GetTempPath(), $"incident-hero-leak-check-{Guid.NewGuid():N}");
        try
        {
            new Workspace(Paths, ScenarioFolders.UnusedLab).Build(scenario, workspace);
            return check(workspace).ToList();
        }
        finally
        {
            Workspace.Remove(workspace);
        }
    }

    // The workspace's files, as paths relative to it with forward slashes, leaving out git's own.
    private static IEnumerable<string> FilesOutsideGit(string workspace) =>
        from file in Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories)
        let relative = Path.GetRelativePath(workspace, file).Replace('\\', '/')
        where !relative.StartsWith(".git/", StringComparison.Ordinal)
        orderby relative
        select relative;
}
