using LedgerApi.Contracts;
using LedgerApi.Data;

namespace LedgerApi.Endpoints;

public static class BalanceEndpoints
{
    public static void MapBalanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts/{accountId}/balance", (string accountId, ILedgerStore store) =>
            Results.Ok(new BalanceResponse(accountId, store.GetBalances(accountId))));
    }
}
