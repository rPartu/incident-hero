using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SettlementWorker.Clients;

namespace SettlementWorker.Messaging;

// Consumes PaymentAccepted events and settles them through ledger-api. Acks only after settlement
// succeeds; any failure rejects with requeue, which is how a poison message loops until it hits the
// queue's delivery limit and moves to the dead-letter queue. This must be basic.reject rather than
// basic.nack: since RabbitMQ 4.3, a same-consumer nack-requeue no longer counts toward the limit.
public sealed class SettlementConsumer(IConnection connection, LedgerClient ledger, ILogger<SettlementConsumer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, args) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<PaymentAccepted>(args.Body.Span)
                    ?? throw new JsonException("Empty PaymentAccepted message.");

                await ledger.SettleAsync(message.PaymentId, stoppingToken);
                logger.LogInformation("Payment {PaymentId} settled", message.PaymentId);
                await channel.BasicAckAsync(args.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (JsonException ex)
            {
                // A message that can't be read will never succeed: it is redelivered until RabbitMQ
                // dead-letters it. Logged as an error so it isn't mistaken for a ledger outage.
                logger.LogError(ex, "Unreadable PaymentAccepted message in delivery {DeliveryTag}; it will be redelivered until it is dead-lettered", args.DeliveryTag);
                await channel.BasicRejectAsync(args.DeliveryTag, requeue: true, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to settle delivery {DeliveryTag} (redelivered: {Redelivered}); it will be redelivered", args.DeliveryTag, args.Redelivered);
                await channel.BasicRejectAsync(args.DeliveryTag, requeue: true, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(SettlementTopology.QueueName, autoAck: false, consumer, stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
