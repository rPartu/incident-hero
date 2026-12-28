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
    // Accepts a payment as a small saga: record a pending ledger entry, ask the provider to authorise
    // it, then complete the entry. If any step after the first fails, the entry stays pending and
    // PendingPaymentVoider later voids it at the provider and in the ledger, so the books match the
    // error the client was given. The client's Idempotency-Key is passed to the ledger and the
    // provider unchanged, so resubmitting a payment reuses its entry instead of recording it twice.
    // The payment ID is the ledger entry ID.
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
            RecordedEntry? entry;
            try
            {
                entry = await ledger.RecordEntryAsync(
                    idempotencyKey!, payment.AccountId!, payment.AmountMinor, payment.Currency!, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                // HttpRequestException: ledger-api unreachable or a non-success status.
                // ExecutionRejectedException: the resilience handler gave up (timeout or open circuit).
                logger.LogError(ex, "Ledger could not record payment for account {AccountId}", ForLog(payment.AccountId));
                return LedgerUnavailable();
            }

            if (entry is null)
            {
                logger.LogWarning("Idempotency key {IdempotencyKey} reused for a different payment", ForLog(idempotencyKey));
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Idempotency key already used",
                    detail: $"Idempotency key '{idempotencyKey}' was already used for a different payment.");
            }

            if (entry.Status is "Voiding" or "Voided")
            {
                logger.LogWarning("Payment {PaymentId} was retried after it was cancelled", entry.EntryId);
                return PaymentCancelled(idempotencyKey!);
            }

            try
            {
                await provider.AuthorizeAsync(
                    idempotencyKey!, payment.AccountId!, payment.AmountMinor, payment.Currency!, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                logger.LogError(ex, "Payment provider could not authorise payment {PaymentId}", entry.EntryId);
                return Results.Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Payment provider unavailable",
                    detail: "The payment was not accepted because the payment provider did not authorise it.");
            }

            bool completed;
            try
            {
                completed = await ledger.MoveAsync(entry.EntryId, "Completed", cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException)
            {
                logger.LogError(ex, "Ledger could not complete payment {PaymentId}", entry.EntryId);
                return LedgerUnavailable();
            }

            if (!completed)
            {
                // The voider claimed the entry while this request was still running.
                logger.LogWarning("Payment {PaymentId} was cancelled before it could complete", entry.EntryId);
                return PaymentCancelled(idempotencyKey!);
            }

            logger.LogInformation(
                "Payment {PaymentId} recorded: {AmountMinor} {Currency} to account {AccountId}",
                entry.EntryId, payment.AmountMinor, ForLog(payment.Currency), ForLog(payment.AccountId));

            await SettlementPublisher.PublishPaymentAcceptedAsync(connection, entry.EntryId, cancellationToken);

            return Results.Created((string?)null, new PaymentResponse(entry.EntryId));
        });
    }

    // Values the client sent, with line breaks removed, so a crafted value can't pass for a separate
    // log line in a plain-text view of the logs.
    private static string? ForLog(string? clientValue) => clientValue?.Replace("\r", "").Replace("\n", "");

    private static IResult LedgerUnavailable() => Results.Problem(
        statusCode: StatusCodes.Status502BadGateway,
        title: "Ledger unavailable",
        detail: "The payment was not accepted because ledger-api could not be reached.");

    private static IResult PaymentCancelled(string idempotencyKey) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Payment cancelled",
        detail: $"The payment with idempotency key '{idempotencyKey}' was cancelled. Send it again with a new key.");
}
