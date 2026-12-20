using Microsoft.Extensions.DependencyInjection;
using ScenarioHarness;
using ScenarioHarness.Triggers;

namespace ScenarioHarness.Tests;

// Checks how the harness picks the trigger for a scenario: by the one trigger file in the scenario's
// folder. Uses fake triggers in a temporary scenarios folder, so it needs neither git nor the lab,
// and checks the real scenarios against the triggers the harness registers.
public sealed class TriggerCommandTests : IDisposable
{
    private readonly string _repoRoot = Directory.CreateTempSubdirectory("incident-hero-triggers-").FullName;

    public void Dispose() => Directory.Delete(_repoRoot, recursive: true);

    [Fact]
    public async Task Runs_the_trigger_whose_file_is_in_the_scenario_folder()
    {
        var wireMock = new FakeTrigger("wiremock.json");
        var sql = new FakeTrigger("trigger.sql");
        var path = AddScenarioFile("slow-provider", "wiremock.json");

        await new TriggerCommand([wireMock, sql], new HarnessPaths(_repoRoot)).RunAsync("slow-provider", TestContext.Current.CancellationToken);

        Assert.Equal([path], wireMock.Paths);
        Assert.Empty(sql.Paths);
    }

    [Fact]
    public void Fails_when_the_scenario_has_no_trigger_file()
    {
        AddScenarioFile("no-trigger", "answer-key.md");

        var error = Assert.Throws<HarnessException>(() => Command(new FakeTrigger("wiremock.json")).Find("no-trigger"));
        Assert.Contains("has no trigger file. Add one of: wiremock.json", error.Message);
    }

    [Fact]
    public void Fails_when_the_scenario_has_more_than_one_trigger_file()
    {
        AddScenarioFile("two-triggers", "wiremock.json");
        AddScenarioFile("two-triggers", "trigger.sql");

        var error = Assert.Throws<HarnessException>(
            () => Command(new FakeTrigger("wiremock.json"), new FakeTrigger("trigger.sql")).Find("two-triggers"));
        Assert.Contains("more than one trigger file", error.Message);
    }

    [Fact]
    public void Fails_for_a_scenario_that_does_not_exist()
    {
        var error = Assert.Throws<HarnessException>(() => Command(new FakeTrigger("wiremock.json")).Find("missing"));
        Assert.Contains("No scenario 'missing'", error.Message);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../elsewhere")]
    [InlineData("")]
    public void Refuses_a_scenario_name_that_is_a_path(string scenario)
    {
        var error = Assert.Throws<HarnessException>(() => Command(new FakeTrigger("wiremock.json")).Find(scenario));
        Assert.Contains("isn't a scenario name", error.Message);
    }

    [Fact]
    public void Refuses_two_triggers_for_the_same_file()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => Command(new FakeTrigger("wiremock.json"), new FakeTrigger("wiremock.json")));
        Assert.Contains("More than one trigger runs wiremock.json", error.Message);
    }

    [Theory]
    [MemberData(nameof(ScenarioFolders.All), MemberType = typeof(ScenarioFolders))]
    public void Every_scenario_has_one_trigger_file_the_harness_can_run(string scenario)
    {
        using var services = new ServiceCollection().AddScenarioHarness(ScenarioFolders.RepositoryRoot).BuildServiceProvider();

        var (trigger, path) = services.GetRequiredService<TriggerCommand>().Find(scenario);

        Assert.True(File.Exists(path), $"Scenario '{scenario}': {path} doesn't exist.");
        Assert.Equal(trigger.FileName, Path.GetFileName(path));
    }

    private TriggerCommand Command(params ITrigger[] triggers) => new(triggers, new HarnessPaths(_repoRoot));

    private string AddScenarioFile(string scenario, string fileName)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_repoRoot, "scenarios", scenario));
        var path = Path.Combine(directory.FullName, fileName);
        File.WriteAllText(path, "{}");
        return path;
    }

    // Records the trigger files it was asked to run, instead of touching the lab.
    private sealed class FakeTrigger(string fileName) : ITrigger
    {
        public string FileName => fileName;

        public List<string> Paths { get; } = [];

        public Task<string> TriggerAsync(string path, CancellationToken cancellationToken)
        {
            Paths.Add(path);
            return Task.FromResult("ran.");
        }
    }
}
