namespace SettlementWorker.Clients;

public sealed class LedgerClient(HttpClient httpClient)
{
    public async Task SettleAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync($"/entries/{paymentId}/settle", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
