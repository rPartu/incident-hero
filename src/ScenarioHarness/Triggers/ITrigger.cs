namespace ScenarioHarness.Triggers;

// One kind of trigger: a way of setting a fault off in the running lab, such as changing how the
// stubbed provider answers. A scenario picks the kind by the trigger file in its folder, and the
// file holds what that scenario sets off.
public interface ITrigger
{
    // The name of the trigger file this kind runs, such as wiremock.json.
    string FileName { get; }

    // Sets the fault off from the trigger file at path, and returns a line saying what it did.
    Task<string> TriggerAsync(string path, CancellationToken cancellationToken);
}
