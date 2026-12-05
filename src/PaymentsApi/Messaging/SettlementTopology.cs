using RabbitMQ.Client;

namespace PaymentsApi.Messaging;

// Declares the settlement queue and its dead-letter exchange/queue. Declaring is idempotent, so
// the publisher and settlement-worker can each declare it at startup and either can start first.
public static class SettlementTopology
{
    public const string QueueName = "settlement";
    public const string DeadLetterExchangeName = "settlement-dead-letter";
    public const string DeadLetterQueueName = "settlement-dead-letter";

    public static async Task DeclareAsync(IConnection connection, CancellationToken cancellationToken = default)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            DeadLetterExchangeName, ExchangeType.Fanout, durable: true, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            DeadLetterQueueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(
            DeadLetterQueueName, DeadLetterExchangeName, routingKey: string.Empty, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = 5,
                ["x-dead-letter-exchange"] = DeadLetterExchangeName,
            },
            cancellationToken: cancellationToken);
    }
}
