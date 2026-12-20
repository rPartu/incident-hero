using System.Diagnostics;

namespace ScenarioHarness;

// Runs git and returns its exit code and output. The harness only needs a few git commands, so it
// shells out to git rather than taking a library dependency.
public static class Git
{
    public static GitResult Run(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git. Is it installed and on the PATH?");
        // Read stderr while reading stdout: reading them one after the other can deadlock if git
        // fills the stderr pipe while the harness is still waiting for stdout to end.
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new GitResult(process.ExitCode, (output + error.Result).Trim());
    }
}

public sealed record GitResult(int ExitCode, string Output)
{
    public bool Succeeded => ExitCode == 0;
}
