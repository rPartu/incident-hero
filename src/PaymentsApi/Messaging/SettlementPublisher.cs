using System.Text.Json;
using RabbitMQ.Client;

namespace PaymentsApi.Messaging;

// Publishes to the settlement queue through the default exchange, as design.md decided: the queue
// name is the routing key, so no custom exchange or bindings are needed.
public static class SettlementPublisher
{
    public static async Task PublishPaymentAcceptedAsync(
        IConnection connection, Guid paymentId, CancellationToken cancellationToken = default)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        var body = JsonSerializer.SerializeToUtf8Bytes(new PaymentAccepted(paymentId));
        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: SettlementTopology.QueueName,
            body: body,
            cancellationToken: cancellationToken);
    }
}
