using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace IncidentHero.IntegrationTests;

// Publishes a malformed message directly to the settlement queue and checks RabbitMQ's delivery
// limit moves it to the dead-letter queue once settlement-worker's nacks exhaust the 5 retries.
// It uses the services' own topology rather than declaring one, so it tests what they declare.
public sealed class SettlementDeadLetterTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Malformed_message_reaches_the_dead_letter_queue_after_five_deliveries()
    {
        var connectionString = await fixture.App.GetConnectionStringAsync("rabbitmq", TestContext.Current.CancellationToken);
        Assert.NotNull(connectionString);
        await using var connection = await new ConnectionFactory { Uri = new Uri(connectionString) }.CreateConnectionAsync(TestContext.Current.CancellationToken);

        // payments-api and settlement-worker declare the queues at startup, but the fixture only
        // knows their processes are running, not that they have finished declaring.
        await Eventually.UntilAsync(
            "the services to declare the settlement queues",
            async () => await QueueExistsAsync(connection, "settlement") && await QueueExistsAsync(connection, "settlement-dead-letter"));

        await using var channel = await connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);
        await channel.BasicPublishAsync(exchange: string.Empty, routingKey: "settlement", body: "not valid json"u8.ToArray(), cancellationToken: TestContext.Current.CancellationToken);

        var deadLettered = await Eventually.UntilAsync(
            "the malformed message to reach settlement-dead-letter",
            () => channel.BasicGetAsync("settlement-dead-letter", autoAck: true, TestContext.Current.CancellationToken));
        Assert.Equal("not valid json", Encoding.UTF8.GetString(deadLettered.Body.ToArray()));
    }

    // A passive declare checks a queue exists without creating it. If it doesn't, RabbitMQ closes
    // the channel, so each check uses a channel of its own.
    private static async Task<bool> QueueExistsAsync(IConnection connection, string queue)
    {
        await using var channel = await connection.CreateChannelAsync();
        try
        {
            await channel.QueueDeclarePassiveAsync(queue);
            return true;
        }
        catch (OperationInterruptedException)
        {
            return false;
        }
    }
}
