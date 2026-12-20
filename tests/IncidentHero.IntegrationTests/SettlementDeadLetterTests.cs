using System.Text;
using RabbitMQ.Client;

namespace IncidentHero.IntegrationTests;

// Publishes a malformed message directly to the settlement queue and verifies RabbitMQ's delivery
// limit moves it to the dead-letter queue once settlement-worker's nacks exhaust the 5 retries.
public sealed class SettlementDeadLetterTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Malformed_message_reaches_the_dead_letter_queue_after_five_deliveries()
    {
        var connectionString = await fixture.App.GetConnectionStringAsync("rabbitmq");
        await using var connection = await new ConnectionFactory { Uri = new Uri(connectionString!) }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        // Declaring here too (it's idempotent) avoids a race with payments-api/settlement-worker's own
        // startup declare: both queues must exist before we publish and poll below.
        await channel.ExchangeDeclareAsync("settlement-dead-letter", ExchangeType.Fanout, durable: true);
        await channel.QueueDeclareAsync("settlement-dead-letter", durable: true, exclusive: false, autoDelete: false);
        await channel.QueueBindAsync("settlement-dead-letter", "settlement-dead-letter", routingKey: string.Empty);
        await channel.QueueDeclareAsync(
            "settlement",
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = 5,
                ["x-dead-letter-exchange"] = "settlement-dead-letter",
            });

        await channel.BasicPublishAsync(exchange: string.Empty, routingKey: "settlement", body: "not valid json"u8.ToArray());

        BasicGetResult? deadLettered = null;
        for (var attempt = 0; deadLettered is null && attempt < 30; attempt++)
        {
            deadLettered = await channel.BasicGetAsync("settlement-dead-letter", autoAck: true);
            if (deadLettered is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }

        Assert.NotNull(deadLettered);
        Assert.Equal("not valid json", Encoding.UTF8.GetString(deadLettered!.Body.ToArray()));
    }
}
