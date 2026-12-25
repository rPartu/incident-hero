using System.Text.Json;

namespace ScenarioHarness.Triggers;

// Publishes one message to a queue on the running lab's RabbitMQ broker, through the default
// exchange, so the routing key is the queue's name. It runs rabbitmqadmin, which the management
// image ships, inside the lab's RabbitMQ container: Aspire generates the broker's password and gives
// it to the container as RABBITMQ_DEFAULT_PASS, so rabbitmqadmin reads it there and the harness never
// sees it. The container is the one with the dev lab's label, which labs started by the tests don't
// have, so this never publishes to one of theirs.
public sealed class RabbitMqTrigger(LabSettings lab) : ITrigger
{
    // Run by the shell inside the container, which expands the variables. The routing key arrives as
    // $1 rather than pasted into the script, and the payload on stdin.
    private const string Publish =
        "RABBITMQADMIN_USERNAME=\"$RABBITMQ_DEFAULT_USER\" RABBITMQADMIN_PASSWORD=\"$RABBITMQ_DEFAULT_PASS\" " +
        "exec rabbitmqadmin --non-interactive publish message --routing-key \"$1\" --payload-file -";

    // rabbitmqadmin exits 0 whether or not a queue took the message, and says which in its output.
    private const string Routed = "routed successfully";
    private const string NotRouted = "NOT routed";

    public string FileName => "publish.json";

    public async Task<string> TriggerAsync(string path, CancellationToken cancellationToken)
    {
        var (routingKey, payload) = Read(await File.ReadAllTextAsync(path, cancellationToken));
        var container = FindContainer();

        var result = Docker.Run(["exec", "-i", container, "sh", "-c", Publish, "sh", routingKey], payload);
        if (result.Succeeded && result.Output.Contains(NotRouted, StringComparison.Ordinal))
        {
            throw new HarnessException(
                $"The broker ({container}) took the message but routed it to no queue: is there a queue named '{routingKey}'? If the lab has just started, wait until its services have declared their queues.");
        }

        if (!result.Succeeded || !result.Output.Contains(Routed, StringComparison.Ordinal))
        {
            throw new HarnessException($"Publishing {FileName} failed in the broker ({container}): {result.Message}");
        }

        return $"published one message from {FileName} to the queue '{routingKey}' on the broker ({container}).";
    }

    // The file names the queue and holds the message body as JSON:
    // { "routingKey": "settlement", "payload": { ... } }.
    private (string RoutingKey, string Payload) Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var routingKey = root.TryGetProperty("routingKey", out var key) && key.ValueKind == JsonValueKind.String
            ? key.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(routingKey))
        {
            throw new HarnessException($"{FileName} has no \"routingKey\": name the queue to publish to.");
        }

        if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            throw new HarnessException($"{FileName} has no \"payload\": add the message body to publish.");
        }

        return (routingKey, payload.GetRawText());
    }

    private string FindContainer() =>
        Docker.ContainersWithLabel(lab.BrokerLabel) switch
        {
            [var container] => container,
            null or [] => throw new HarnessException(
                $"The lab isn't running (no running container has the label {lab.BrokerLabel}). Start it first, from the scenario workspace."),
            var containers => throw new HarnessException(
                $"More than one running container has the label {lab.BrokerLabel} ({string.Join(", ", containers)}). Stop all but the lab's RabbitMQ."),
        };
}
