using ScenarioHarness.Triggers;

namespace ScenarioHarness;

// Sets a scenario's fault off in the running lab. The scenario's folder holds exactly one trigger
// file, and its name says which kind of trigger runs it, so a new scenario that reuses a kind of
// trigger needs no code: only a new kind needs a new ITrigger.
public sealed class TriggerCommand
{
    private readonly ITrigger[] _triggers;
    private readonly HarnessPaths _paths;

    public TriggerCommand(IEnumerable<ITrigger> triggers, HarnessPaths paths)
    {
        _triggers = [.. triggers];
        _paths = paths;

        var clash = _triggers.GroupBy(trigger => trigger.FileName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (clash is not null)
        {
            throw new InvalidOperationException(
                $"More than one trigger runs {clash.Key}: {string.Join(", ", clash.Select(trigger => trigger.GetType().Name))}.");
        }
    }

    public async Task RunAsync(string scenario, CancellationToken cancellationToken)
    {
        var (trigger, path) = Find(scenario);
        var done = await trigger.TriggerAsync(path, cancellationToken);
        Console.WriteLine($"Triggered '{scenario}': {done} The scenario's answer key says what to expect.");
    }

    // Finds the one trigger whose file is in the scenario's folder.
    public (ITrigger Trigger, string Path) Find(string scenario)
    {
        var directory = _paths.ScenarioDirectory(scenario);
        if (!Directory.Exists(directory))
        {
            throw new HarnessException($"No scenario '{scenario}': {directory} doesn't exist.");
        }

        var found = _triggers.Where(trigger => File.Exists(Path.Combine(directory, trigger.FileName))).ToArray();
        return found switch
        {
            [var trigger] => (trigger, Path.Combine(directory, trigger.FileName)),
            [] => throw new HarnessException(
                $"Scenario '{scenario}' has no trigger file. Add one of: {string.Join(", ", _triggers.Select(trigger => trigger.FileName))}."),
            _ => throw new HarnessException(
                $"Scenario '{scenario}' has more than one trigger file ({string.Join(", ", found.Select(trigger => trigger.FileName))}). Keep one."),
        };
    }
}
