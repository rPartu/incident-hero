namespace ScenarioHarness;

// Plants a scenario's defect in a throwaway git worktree, and removes it again. Only one scenario
// worktree exists at a time.
public sealed class Worktree(HarnessPaths paths)
{
    // Creates the worktree from the current commit and applies the scenario's defect patch there. If
    // the patch doesn't apply, the worktree is removed again, so a failed apply leaves nothing behind.
    public void Apply(string scenario)
    {
        var defectPatch = Path.Combine(paths.ScenarioDirectory(scenario), "defect.patch");
        if (!File.Exists(defectPatch))
        {
            throw new HarnessException($"No scenario '{scenario}': {defectPatch} doesn't exist.");
        }

        if (Directory.Exists(paths.Worktree))
        {
            throw new HarnessException($"A scenario worktree already exists at {paths.Worktree}. Run reset first.");
        }

        var added = Git.Run(paths.RepoRoot, "worktree", "add", "--detach", paths.Worktree, "HEAD");
        if (!added.Succeeded)
        {
            throw new HarnessException($"Could not create the worktree: {added.Output}");
        }

        var applied = Git.Run(paths.Worktree, "apply", defectPatch);
        if (!applied.Succeeded)
        {
            Git.Run(paths.RepoRoot, "worktree", "remove", "--force", paths.Worktree);
            throw new HarnessException(
                $"The defect patch for '{scenario}' doesn't apply to the current commit, so no worktree was left: {applied.Output}");
        }

        Console.WriteLine($"""
            Applied '{scenario}' in {paths.Worktree}.
            Stop the main lab first (both use ports 3000 and 9091), then start the lab from the worktree:
              dotnet run --project {Path.Combine(paths.Worktree, "src", "IncidentHero.AppHost")}
            """);
    }

    // Removes the worktree, discarding anything changed in it.
    public void Reset()
    {
        if (!Directory.Exists(paths.Worktree))
        {
            Console.WriteLine("No scenario worktree to remove.");
            return;
        }

        var removed = Git.Run(paths.RepoRoot, "worktree", "remove", "--force", paths.Worktree);
        if (!removed.Succeeded)
        {
            throw new HarnessException($"Could not remove {paths.Worktree}: {removed.Output}");
        }

        Console.WriteLine($"Removed {paths.Worktree}.");
    }
}
