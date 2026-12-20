namespace PaymentsApi.Clients;

public sealed class ProviderClient(HttpClient http)
{
    // The Idempotency-Key lets the provider recognise a retried call, so it can't authorise a
    // payment twice.
    public async Task AuthorizeAsync(
        string idempotencyKey, string accountId, long amountMinor, string currency, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/authorize")
        {
            Content = JsonContent.Create(new AuthorizationRequest(accountId, amountMinor, currency)),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private sealed record AuthorizationRequest(string AccountId, long AmountMinor, string Currency);
}
