namespace ScenarioHarness;

// Runs docker, for the few docker commands the harness needs to reach the lab's containers.
public static class Docker
{
    public static CommandResult Run(IEnumerable<string> arguments, string? standardInput = null) =>
        ExternalCommand.Run("docker", Environment.CurrentDirectory, arguments, standardInput);

    // The names of the containers that mount the volume, stopped ones too when includeStopped is set.
    // Null when Docker can't be reached: not installed, or its daemon isn't running.
    public static IReadOnlyList<string>? ContainersUsing(string volume, bool includeStopped)
    {
        string[] arguments = includeStopped
            ? ["ps", "--all", "--filter", $"volume={volume}", "--format", "{{.Names}}"]
            : ["ps", "--filter", $"volume={volume}", "--format", "{{.Names}}"];
        try
        {
            var result = Run(arguments);
            return result.Succeeded
                ? result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : null;
        }
        catch (CommandNotFoundException)
        {
            return null;
        }
    }
}
