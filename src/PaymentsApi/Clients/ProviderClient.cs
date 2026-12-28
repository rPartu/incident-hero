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

    // Cancels the authorisation made under this key, if there is one. The provider answers success
    // either way, so a void can be repeated safely.
    public async Task VoidAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/void");
        request.Headers.Add("Idempotency-Key", idempotencyKey);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private sealed record AuthorizationRequest(string AccountId, long AmountMinor, string Currency);
}
