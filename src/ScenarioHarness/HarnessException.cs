namespace ScenarioHarness;

// A failure the person running the harness can act on. Program prints the message, without a stack
// trace, and exits with 1.
public sealed class HarnessException(string message) : Exception(message);
