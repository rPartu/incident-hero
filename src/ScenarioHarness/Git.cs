namespace ScenarioHarness;

// Runs git, for the few git commands the harness needs.
public static class Git
{
    public static CommandResult Run(string workingDirectory, params string[] arguments) =>
        ExternalCommand.Run("git", workingDirectory, arguments);
}
