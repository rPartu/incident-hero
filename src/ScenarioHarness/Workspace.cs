using System.Formats.Tar;
using System.Xml.Linq;

namespace ScenarioHarness;

// Builds the workspace an investigator gets: a fresh git repository holding only the lab's code at
// the current commit, with a scenario's defect already in it. It has one commit, so there is no
// history or diff that shows the defect, and none of the repo's scenario material (patches, answer
// keys, regression tests, this harness, the docs).
public sealed class Workspace(HarnessPaths paths, LabSettings lab)
{
    // The repo paths copied into a workspace. Anything not listed stays out, so a new top-level
    // folder is kept out until someone adds it here. All of src/ is in, apart from this harness,
    // which knows the scenarios, and the incident agent, whose instructions and category list would
    // tell the code under investigation what the agent looks for.
    private static readonly string[] IncludedPaths =
    [
        "src/",
        ":(exclude)src/ScenarioHarness",
        ":(exclude)src/IncidentHero.Agent",
        "tests/IncidentHero.IntegrationTests",
        "grafana/",
        "IncidentHero.slnx",
        "Directory.Build.props",
        "Directory.Packages.props",
        "global.json",
        ".config/",
        ".editorconfig",
        ".gitattributes",
        ".gitignore",
    ];

    // The apply command: builds the scenario's workspace beside the repo.
    public void Apply(string scenario)
    {
        if (Directory.Exists(paths.Workspace))
        {
            throw new HarnessException($"A workspace already exists at {paths.Workspace}. Run reset first.");
        }

        var commit = Build(scenario, paths.Workspace);
        Console.WriteLine($"""
            Applied '{scenario}' to commit {commit} in {paths.Workspace}.
            Stop the main lab first (both use ports 3000, 8000 and 9091), then start the lab from the workspace:
              dotnet run --project {Path.Combine(paths.Workspace, "src", "IncidentHero.AppHost")}
            """);
    }

    // The reset command: deletes the workspace, discarding anything changed in it, and the lab's
    // ledger data. A lab started from the workspace uses the same Docker volume as the main lab, so
    // without this the main lab would start on the scenario's schema and data. Docker won't remove a
    // volume while any container, even a stopped one, refers to it, so reset checks for one first
    // and changes nothing if it finds one.
    public void Reset()
    {
        var containers = Docker.ContainersUsing(lab.LedgerVolume, includeStopped: true);
        if (containers is [_, ..])
        {
            throw new HarnessException($"""
                The lab's ledger data (Docker volume {lab.LedgerVolume}) is in use by: {string.Join(", ", containers)}.
                Stop the lab first. If no lab is running, an AppHost that was killed left the container behind; `docker rm <name>` removes it.
                Nothing was removed.
                """);
        }

        if (Directory.Exists(paths.Workspace))
        {
            Remove(paths.Workspace);
            Console.WriteLine($"Removed {paths.Workspace}.");
        }
        else
        {
            Console.WriteLine("No workspace to remove.");
        }

        if (containers is null)
        {
            Console.WriteLine($"""
                Docker can't be reached, so the lab's ledger data wasn't checked. Once Docker is running, remove it with:
                  docker volume rm {lab.LedgerVolume}
                """);
            return;
        }

        var removal = Docker.Run(["volume", "rm", lab.LedgerVolume]);
        if (removal.Succeeded)
        {
            Console.WriteLine($"Removed the lab's ledger data (Docker volume {lab.LedgerVolume}).");
        }
        else if (removal.Error.Contains("no such volume", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("No ledger data to remove.");
        }
        else
        {
            throw new HarnessException(
                $"Removed the workspace, but not the lab's ledger data (Docker volume {lab.LedgerVolume}): {removal.Message}");
        }
    }

    // Builds the workspace for a scenario into a folder that must not exist yet, and returns the
    // commit of this repo it was built from. If any step fails, the folder is deleted again.
    public string Build(string scenario, string folder)
    {
        var defectPatch = Path.Combine(paths.ScenarioDirectory(scenario), "defect.patch");
        if (!File.Exists(defectPatch))
        {
            throw new HarnessException($"No scenario '{scenario}': {defectPatch} doesn't exist.");
        }

        if (Path.Exists(folder))
        {
            throw new HarnessException($"{folder} already exists.");
        }

        var commit = RunGit(paths.RepoRoot, "Could not read the current commit", "rev-parse", "--short", "HEAD");
        try
        {
            CopyCommittedFiles(folder);
            // The repository is created before the patch is applied: git apply run outside a
            // repository would treat a repository the folder happens to sit in as its own.
            RunGit(folder, "Could not create the workspace repository", "init", "--quiet", "--initial-branch=main");
            RunGit(folder, $"The defect patch for '{scenario}' doesn't apply to the current commit", "apply", defectPatch);
            KeepProjectsThatExist(Path.Combine(folder, "IncidentHero.slnx"));
            RunGit(folder, "Could not stage the workspace files", "add", "--all");
            // A fixed, neutral author, and no signing, so the commit doesn't depend on (or reveal)
            // the machine's git configuration.
            RunGit(folder, "Could not commit the workspace files",
                "-c", "user.name=Lab", "-c", "user.email=lab@localhost", "-c", "commit.gpgsign=false",
                "commit", "--quiet", "--message", "Import the payments lab");
        }
        catch (HarnessException ex)
        {
            Remove(folder);
            throw new HarnessException($"Could not build the workspace for '{scenario}', so no folder was left: {ex.Message}");
        }

        return commit;
    }

    // Deletes a workspace folder. Git makes the files under .git/objects read-only, and Windows won't
    // delete a read-only file, so the attribute is cleared first.
    public static void Remove(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(folder, recursive: true);
    }

    // Copies the committed files under IncludedPaths, as git archive writes them, into the folder.
    // Line endings are forced to LF so the workspace is the same on every OS: with Windows' default
    // settings git would write CRLF, and the defect patch (LF) would no longer apply.
    private void CopyCommittedFiles(string folder)
    {
        var archive = Path.Combine(Path.GetTempPath(), $"incident-hero-workspace-{Guid.NewGuid():N}.tar");
        try
        {
            RunGit(paths.RepoRoot, "Could not export the lab's files",
                ["-c", "core.autocrlf=false", "-c", "core.eol=lf",
                 "archive", "--format=tar", $"--output={archive}", "HEAD", "--", .. IncludedPaths]);
            Directory.CreateDirectory(folder);
            TarFile.ExtractToDirectory(archive, folder, overwriteFiles: false);
        }
        finally
        {
            File.Delete(archive);
        }
    }

    // The solution file lists every project in the repo, including ones left out of the workspace,
    // which would break the build there. This drops the entries whose project file isn't present.
    private static void KeepProjectsThatExist(string solutionFile)
    {
        var solution = XDocument.Load(solutionFile, LoadOptions.PreserveWhitespace);
        var folder = Path.GetDirectoryName(solutionFile)!;
        var missing = solution.Descendants("Project")
            .Where(project => !File.Exists(Path.Combine(folder, (string)project.Attribute("Path")!)))
            .ToList();
        foreach (var project in missing)
        {
            // Remove the indentation before the entry too, so no blank line is left behind.
            if (project.PreviousNode is XText indentation && string.IsNullOrWhiteSpace(indentation.Value))
            {
                indentation.Remove();
            }

            project.Remove();
        }

        File.WriteAllText(solutionFile, solution.ToString(SaveOptions.DisableFormatting).TrimEnd() + "\n");
    }

    private static string RunGit(string workingDirectory, string failure, params string[] arguments)
    {
        var result = Git.Run(workingDirectory, arguments);
        return result.Succeeded ? result.Output : throw new HarnessException($"{failure}: {result.Message}");
    }
}
