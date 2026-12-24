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
                DateTimeOffset.UtcNow, EntryStatus.Pending);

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

            return Results.Created((string?)null, new EntryResponse(stored.Id, stored.Status));
        });

        // Moves an entry to a new status. Each target has one status it can be reached from, so an
        // entry only ever goes Pending -> Completed or Pending -> Voiding -> Voided.
        app.MapPost("/entries/{entryId:guid}/status", (
            Guid entryId, StatusChangeRequest request, ILedgerStore store, ILogger<Program> logger) =>
        {
            var to = request.Status!.Value;
            EntryStatus? from = to switch
            {
                EntryStatus.Completed or EntryStatus.Voiding => EntryStatus.Pending,
                EntryStatus.Voided => EntryStatus.Voiding,
                _ => null,
            };

            var entry = from is null ? store.TryGet(entryId) : store.Move(entryId, from.Value, to);
            if (entry is null)
            {
                logger.LogWarning("Status change requested for unknown entry {EntryId}", entryId);
                return Results.NotFound();
            }

            if (from is null || entry.Status != to)
            {
                logger.LogWarning(
                    "Entry {EntryId} can't move from {Status} to {RequestedStatus}", entryId, entry.Status, to);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Status change not allowed",
                    detail: $"Entry {entryId} is {entry.Status} and can't move to {to}.");
            }

            logger.LogInformation("Entry {EntryId} is {Status}", entryId, entry.Status);
            return Results.Ok(new SettlementResponse(entry.Id, entry.SettledAtUtc is not null, entry.Status));
        });

        app.MapPost("/entries/{entryId:guid}/settle", (Guid entryId, ILedgerStore store, ILogger<Program> logger) =>
        {
            var settled = store.MarkSettled(entryId);
            if (settled is null)
            {
                logger.LogWarning("Settle requested for unknown entry {EntryId}", entryId);
                return Results.NotFound();
            }

            if (settled.SettledAtUtc is null)
            {
                logger.LogWarning("Settle requested for entry {EntryId}, which is {Status}", entryId, settled.Status);
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Entry not completed",
                    detail: $"Entry {entryId} is {settled.Status}; only a completed entry can be settled.");
            }

            logger.LogInformation("Entry {EntryId} settled", settled.Id);
            return Results.Ok(new SettlementResponse(settled.Id, Settled: true, settled.Status));
        });

        // Lists the entries that have had a status for longer than an age, so the reconciler can find
        // payments that never finished. An age of zero lists every entry with that status.
        app.MapGet("/entries", (EntryStatus status, int olderThanSeconds, ILedgerStore store) =>
        {
            if (olderThanSeconds < 0)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid age",
                    detail: "olderThanSeconds can't be negative.");
            }

            var entries = store.List(status, DateTimeOffset.UtcNow.AddSeconds(-olderThanSeconds));
            return Results.Ok(entries.Select(e => new EntrySummary(e.Id, e.IdempotencyKey, e.Status)));
        });

        // Reports an entry's status and settlement status.
        app.MapGet("/entries/{entryId:guid}", (Guid entryId, ILedgerStore store) =>
        {
            var entry = store.TryGet(entryId);
            return entry is null
                ? Results.NotFound()
                : Results.Ok(new SettlementResponse(entry.Id, entry.SettledAtUtc is not null, entry.Status));
        });
    }
}
