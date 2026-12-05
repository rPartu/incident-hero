using LedgerApi.Contracts;
using LedgerApi.Data;

namespace LedgerApi.Endpoints;

public static class EntryEndpoints
{
    // Records an entry. A repeat with the same idempotency key returns the entry recorded the first
    // time; a repeat with the same key but a different account, amount or currency is a 409.
    public static void MapEntryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/entries", (EntryRequest request, ILedgerStore store) =>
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
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Idempotency key already used",
                    detail: $"Idempotency key '{request.IdempotencyKey}' was already used for a different entry.");
            }

            return Results.Created((string?)null, new EntryResponse(stored.Id));
        });
    }
}
