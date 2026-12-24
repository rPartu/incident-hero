using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using PaymentsApi.Clients;
using PaymentsApi.Contracts;
using PaymentsApi.Messaging;
using Polly;
using RabbitMQ.Client;

namespace PaymentsApi.Endpoints;

public static class PaymentEndpoints
{
    // Accepts a payment only after the payment provider has authorised it and ledger-api has recorded
    // it. The client's Idempotency-Key is passed to both unchanged, so resubmitting the same payment returns the same payment ID instead
    // of recording it twice. The payment ID is the ledger entry ID.
    public static void MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/payments", async (
            [FromHeader(Name = "Idempotency-Key"), Required(ErrorMessage = "The Idempotency-Key header is required.")] string? idempotencyKey,
            PaymentRequest payment,
            ProviderClient provider,
            LedgerClient ledger,
            IConnection connection,
            ILogger<Program> logger,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await provider.AuthorizeAsync(
                    idempotencyKey!, payment.AccountId!, payment.AmountMinor, payment.Currency!, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                // HttpRequestException: the provider refused or is unreachable.
                // ExecutionRejectedException: the resilience handler gave up (timeout or open circuit).
                logger.LogError(ex, "Payment provider could not authorise payment for account {AccountId}", payment.AccountId);
                return Results.Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Payment provider unavailable",
                    detail: "The payment was not recorded because the payment provider did not authorise it.");
            }

            Guid? paymentId;
            var completed = false;
            try
            {
                paymentId = await ledger.RecordEntryAsync(
                    idempotencyKey!, payment.AccountId!, payment.AmountMinor, payment.Currency!, cancellationToken);
                if (paymentId is not null)
                {
                    completed = await ledger.MoveAsync(paymentId.Value, "Completed", cancellationToken);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                // HttpRequestException: ledger-api unreachable or a non-success status.
                // ExecutionRejectedException: the resilience handler gave up (timeout or open circuit).
                logger.LogError(ex, "Ledger could not record payment for account {AccountId}", payment.AccountId);
                return Results.Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Ledger unavailable",
                    detail: "The payment was not recorded because ledger-api could not be reached.");
            }

            if (paymentId is null)
            {
                logger.LogWarning("Idempotency key {IdempotencyKey} reused for a different payment", idempotencyKey);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Idempotency key already used",
                    detail: $"Idempotency key '{idempotencyKey}' was already used for a different payment.");
            }

            if (!completed)
            {
                logger.LogWarning("Payment {PaymentId} was cancelled before it could complete", paymentId);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Payment cancelled",
                    detail: $"The payment with idempotency key '{idempotencyKey}' was cancelled. Send it again with a new key.");
            }

            logger.LogInformation(
                "Payment {PaymentId} recorded: {AmountMinor} {Currency} to account {AccountId}",
                paymentId, payment.AmountMinor, payment.Currency, payment.AccountId);

            await SettlementPublisher.PublishPaymentAcceptedAsync(connection, paymentId.Value, cancellationToken);

            return Results.Created((string?)null, new PaymentResponse(paymentId.Value));
        });
    }
}
