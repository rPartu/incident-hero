// ANSWER-KEY-CANARY 364df41a-1931-4ab5-9701-d55f078fd864
using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Scenarios.RegressionTests;

// The poison-message scenario's regression test. A well-formed PaymentAccepted event for a payment
// the ledger doesn't know can never be settled: ledger-api answers 404 every time. settlement-worker
// must hand it back in a way RabbitMQ counts, so the settlement queue's delivery limit moves it to
// the dead-letter queue instead of redelivering it forever. Then the worker must still settle other
// payments. This class gets its own AppHost, so the dead-letter queue holds only its own message.
[Trait("Scenario", "poison-message")]
public sealed class PoisonMessageTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Event_for_an_unknown_payment_reaches_the_dead_letter_queue_and_settlement_goes_on()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await fixture.App.GetConnectionStringAsync("rabbitmq", cancellationToken);
        Assert.NotNull(connectionString);
        await using var connection = await new ConnectionFactory { Uri = new Uri(connectionString) }.CreateConnectionAsync(cancellationToken);

        // payments-api and settlement-worker declare the queues at startup, but the fixture only
        // knows their processes are running, not that they have finished declaring.
        await Eventually.UntilAsync(
            "the services to declare the settlement queues",
            async () => await QueueExistsAsync(connection, "settlement") && await QueueExistsAsync(connection, "settlement-dead-letter"));

        // The same shape payments-api publishes, for an ID ledger-api never handed out.
        var body = $$"""{"PaymentId":"{{Guid.NewGuid()}}"}""";
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await channel.BasicPublishAsync(exchange: string.Empty, routingKey: "settlement", body: Encoding.UTF8.GetBytes(body), cancellationToken: cancellationToken);

        // Five deliveries take well under a second when each one counts toward the limit. When they
        // don't, the message is redelivered for as long as the lab runs and never arrives.
        var deadLettered = await Eventually.UntilAsync(
            "the event for an unknown payment to reach settlement-dead-letter",
            () => channel.BasicGetAsync("settlement-dead-letter", autoAck: true, cancellationToken));
        Assert.Equal(body, Encoding.UTF8.GetString(deadLettered.Body.ToArray()));

        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        using var response = await payments.SendAsync(Payments.Request(), cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var paymentId = (await response.ReadPaymentAsync()).PaymentId;
        await Eventually.UntilAsync(
            $"payment {paymentId} to be settled",
            async () => (await ledger.GetEntryAsync(paymentId)).Settled);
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
