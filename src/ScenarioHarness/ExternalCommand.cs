using System.ComponentModel;
using System.Diagnostics;

namespace ScenarioHarness;

// Runs a program such as git or docker and returns its exit code and output. The harness needs only
// a few commands from each, so it starts them rather than taking a library dependency.
public static class ExternalCommand
{
    // standardInput, when given, is written to the program's standard input, which is then closed.
    public static CommandResult Run(
        string program, string workingDirectory, IEnumerable<string> arguments, string? standardInput = null)
    {
        var startInfo = new ProcessStartInfo(program)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = standardInput is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Could not start {program}.");
        }
        catch (Win32Exception ex)
        {
            throw new CommandNotFoundException(program, ex);
        }

        using (process)
        {
            // Read stdout and stderr at the same time, and while writing the input: done one after
            // the other, the program can fill one pipe and wait for the harness, which is waiting on
            // another pipe, and both hang.
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (standardInput is not null)
            {
                process.StandardInput.Write(standardInput);
                process.StandardInput.Close();
            }

            process.WaitForExit();
            return new CommandResult(process.ExitCode, output.Result.Trim(), error.Result.Trim());
        }
    }
}

// Output is what the program wrote to stdout; Error is what it wrote to stderr.
public sealed record CommandResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;

    // Both streams, for an error message: programs explain failures on stderr, but not always.
    public string Message => string.Join(Environment.NewLine, new[] { Output, Error }.Where(text => text.Length > 0));
}

// The program isn't installed, or isn't on the PATH.
public sealed class CommandNotFoundException(string program, Exception inner)
    : Exception($"Could not start {program}. Is it installed and on the PATH?", inner)
{
    public string Program { get; } = program;
}
