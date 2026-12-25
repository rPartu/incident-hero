using ScenarioHarness;
using ScenarioHarness.Triggers;

namespace ScenarioHarness.Tests;

// Uses a label no container has, so it never reaches a dev lab running on the same machine. Passes
// with or without Docker: either way no container has that label.
public sealed class RabbitMqTriggerTests : IDisposable
{
    private readonly string _publishFile = Path.Combine(Directory.CreateTempSubdirectory("incident-hero-publish-").FullName, "publish.json");
    private readonly RabbitMqTrigger _trigger = new(LabSettings.Default with { BrokerLabel = $"incident-hero.test={Guid.NewGuid():N}" });

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_publishFile)!, recursive: true);

    [Fact]
    public async Task Says_to_start_the_lab_when_no_container_has_the_broker_label()
    {
        File.WriteAllText(_publishFile, """{ "routingKey": "settlement", "payload": { "PaymentId": "00000000-0000-0000-0000-000000000001" } }""");

        var error = await Assert.ThrowsAsync<HarnessException>(() => _trigger.TriggerAsync(_publishFile, TestContext.Current.CancellationToken));
        Assert.Contains("The lab isn't running", error.Message);
    }

    [Theory]
    [InlineData("""{ "payload": {} }""", "no \"routingKey\"")]
    [InlineData("""{ "routingKey": " ", "payload": {} }""", "no \"routingKey\"")]
    [InlineData("""{ "routingKey": "settlement" }""", "no \"payload\"")]
    public async Task Refuses_a_file_without_a_routing_key_or_a_payload(string json, string expected)
    {
        File.WriteAllText(_publishFile, json);

        var error = await Assert.ThrowsAsync<HarnessException>(() => _trigger.TriggerAsync(_publishFile, TestContext.Current.CancellationToken));
        Assert.Contains(expected, error.Message);
    }
}
