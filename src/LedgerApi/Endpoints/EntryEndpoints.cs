using LedgerApi.Contracts;
using LedgerApi.Data;

namespace LedgerApi.Endpoints;

public static class EntryEndpoints
{
    // Records an entry. A repeat with the same idempotency key returns the entry recorded the first
    // time; a repeat with the same key but a different account, amount or currency is a 409.
    public static void MapEntryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/entries", (EntryRequest request, ILedgerStore store, ILogger<Program> logger) =>
        {
            var newEntry = new LedgerEntry(
                Guid.NewGuid(), request.IdempotencyKey!, request.AccountId!, request.AmountMinor, request.Currency!,
                DateTimeOffset.UtcNow);

            var stored = store.GetOrAdd(newEntry);

            var sameEntry = stored.AccountId == newEntry.AccountId
                && stored.AmountMinor == newEntry.AmountMinor
                && stored.Currency == newEntry.Currency;

            if (!sameEntry)
            {
                logger.LogWarning(
                    "Idempotency key {IdempotencyKey} reused for a different entry; entry {EntryId} was recorded first",
                    request.IdempotencyKey, stored.Id);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Idempotency key already used",
                    detail: $"Idempotency key '{request.IdempotencyKey}' was already used for a different entry.");
            }

            if (stored.Id == newEntry.Id)
            {
                logger.LogInformation(
                    "Entry {EntryId} recorded: {AmountMinor} {Currency} for account {AccountId}",
                    stored.Id, stored.AmountMinor, stored.Currency, stored.AccountId);
            }
            else
            {
                logger.LogInformation(
                    "Entry {EntryId} already recorded for idempotency key {IdempotencyKey}; returning it",
                    stored.Id, request.IdempotencyKey);
            }

            return Results.Created((string?)null, new EntryResponse(stored.Id));
        });

        app.MapPost("/entries/{entryId:guid}/settle", (Guid entryId, ILedgerStore store, ILogger<Program> logger) =>
        {
            var settled = store.MarkSettled(entryId);
            if (settled is null)
            {
                logger.LogWarning("Settle requested for unknown entry {EntryId}", entryId);
                return Results.NotFound();
            }

            logger.LogInformation("Entry {EntryId} settled", settled.Id);
            return Results.Ok(new SettlementResponse(settled.Id, Settled: true));
        });

        // Reports an entry's settlement status.
        app.MapGet("/entries/{entryId:guid}", (Guid entryId, ILedgerStore store) =>
        {
            var entry = store.TryGet(entryId);
            return entry is null
                ? Results.NotFound()
                : Results.Ok(new SettlementResponse(entry.Id, entry.SettledAtUtc is not null));
        });
    }
}
