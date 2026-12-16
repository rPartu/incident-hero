namespace PaymentsApi.Clients;

// Calls the payment provider, a third party (in the lab, a WireMock stub). The base address is set to
// the service discovery name in Program.cs, along with this client's own timeouts and retries.
public sealed class ProviderClient(HttpClient http)
{
    // Asks the provider to authorise a payment. The client's Idempotency-Key goes with it, as real
    // providers expect, so a retried call can't be authorised twice. Any failure throws: a
    // non-success status, a timeout or an open circuit.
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
