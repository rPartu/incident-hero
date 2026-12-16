// Plants a scenario's fault in a throwaway copy of the lab, sets it off, and cleans up:
//
//   dotnet run --project src/ScenarioHarness -- apply <scenario>   defect into a new worktree
//   dotnet run --project src/ScenarioHarness -- trigger <scenario> set the fault off in the running lab
//   dotnet run --project src/ScenarioHarness -- reset              remove the worktree
//
// Each scenario lives in scenarios/<name>/ (defect.patch, fix.patch, trigger.json, runbook.md).
// The worktree sits beside the repo, at ../incident-hero-scenario, so the main checkout never
// changes. Only one scenario worktree exists at a time.
using ScenarioHarness;

var repoRoot = Git.Run(Environment.CurrentDirectory, "rev-parse", "--show-toplevel");
if (!repoRoot.Succeeded)
{
    return Fail("Run the harness from inside the incident-hero repository.");
}

var repo = repoRoot.Output;
var worktree = Path.GetFullPath(Path.Combine(repo, "..", "incident-hero-scenario"));

return args switch
{
    ["apply", var scenario] => Apply(scenario),
    ["trigger", var scenario] => await Trigger(scenario),
    ["reset"] => Reset(),
    _ => Fail("Usage: apply <scenario> | trigger <scenario> | reset"),
};

// Creates the worktree from the current commit and applies the scenario's defect patch there. If
// the patch doesn't apply, the worktree is removed again, so a failed apply leaves nothing behind.
int Apply(string scenario)
{
    var defectPatch = Path.Combine(repo, "scenarios", scenario, "defect.patch");
    if (!File.Exists(defectPatch))
    {
        return Fail($"No scenario '{scenario}': {defectPatch} doesn't exist.");
    }

    if (Directory.Exists(worktree))
    {
        return Fail($"A scenario worktree already exists at {worktree}. Run reset first.");
    }

    var added = Git.Run(repo, "worktree", "add", "--detach", worktree, "HEAD");
    if (!added.Succeeded)
    {
        return Fail($"Could not create the worktree: {added.Output}");
    }

    var applied = Git.Run(worktree, "apply", defectPatch);
    if (!applied.Succeeded)
    {
        Git.Run(repo, "worktree", "remove", "--force", worktree);
        return Fail($"The defect patch for '{scenario}' doesn't apply to the current commit, so no worktree was left: {applied.Output}");
    }

    Console.WriteLine($"""
        Applied '{scenario}' in {worktree}.
        Stop the main lab first (both use ports 3000 and 9091), then start the lab from the worktree:
          dotnet run --project {Path.Combine(worktree, "src", "IncidentHero.AppHost")}
        """);
    return 0;
}

// Sets the scenario's fault off in the lab that is already running. Each scenario's trigger is a
// different kind of action, so each is a few lines here rather than a shared format.
async Task<int> Trigger(string scenario)
{
    switch (scenario)
    {
        case "provider-timeouts":
            // Posts the scenario's WireMock mapping to the stubbed provider's admin API: every
            // authorisation then takes 10 s, until the lab restarts. The mapping has a fixed ID, so
            // triggering twice updates it rather than adding a second one.
            var mapping = await File.ReadAllTextAsync(Path.Combine(repo, "scenarios", scenario, "trigger.json"));
            using (var provider = new HttpClient { BaseAddress = new Uri("http://localhost:9091") })
            {
                try
                {
                    using var response = await provider.PostAsync(
                        "/__admin/mappings", new StringContent(mapping, System.Text.Encoding.UTF8, "application/json"));
                    response.EnsureSuccessStatusCode();
                }
                catch (HttpRequestException ex) when (ex.StatusCode is null)
                {
                    return Fail("The lab isn't running (nothing answers on http://localhost:9091). Start it first, from the scenario worktree.");
                }
            }

            Console.WriteLine("Triggered 'provider-timeouts': the payment provider now takes 10 s per authorisation, until the lab restarts.");
            return 0;

        default:
            return Fail($"No trigger for scenario '{scenario}'.");
    }
}

// Removes the worktree, discarding anything changed in it.
int Reset()
{
    if (!Directory.Exists(worktree))
    {
        Console.WriteLine("No scenario worktree to remove.");
        return 0;
    }

    var removed = Git.Run(repo, "worktree", "remove", "--force", worktree);
    if (!removed.Succeeded)
    {
        return Fail($"Could not remove {worktree}: {removed.Output}");
    }

    Console.WriteLine($"Removed {worktree}.");
    return 0;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
