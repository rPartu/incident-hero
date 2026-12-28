using System.Text.Json;

namespace IncidentHero.IntegrationTests.Support;

// Talks to the stubbed payment provider's admin API (WireMock's /__admin): add a mapping that changes how POST /authorize or POST /void answers, remove it again,
// and count the requests the provider received.
public static class ProviderAdmin
{
    private static readonly TimeSpan ProviderStartTimeout = TimeSpan.FromMinutes(2);

    public static async Task<HttpClient> CreateClientAsync(AppHostFixture fixture)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("payment-provider").WaitAsync(ProviderStartTimeout, TestContext.Current.CancellationToken);
        return fixture.App.CreateHttpClient("payment-provider");
    }

    // Adds a mapping for POST /authorize. Priority 1 beats the AppHost's default stub (WireMock tries
    // lower numbers first). Returns the mapping's ID, for RemoveMappingAsync.
    public static Task<Guid> AddAuthorizeMappingAsync(HttpClient provider, int statusCode, int delayMilliseconds) =>
        AddMappingAsync(provider, "/authorize", statusCode, delayMilliseconds);

    public static Task<Guid> AddVoidMappingAsync(HttpClient provider, int statusCode) =>
        AddMappingAsync(provider, "/void", statusCode, delayMilliseconds: 0);

    private static async Task<Guid> AddMappingAsync(HttpClient provider, string path, int statusCode, int delayMilliseconds)
    {
        var mappingId = Guid.NewGuid();
        var mapping = new
        {
            Guid = mappingId,
            Priority = 1,
            Request = new { Path = path, Methods = new[] { "POST" } },
            Response = new { StatusCode = statusCode, Delay = delayMilliseconds },
        };

        using var response = await provider.PostAsJsonAsync("/__admin/mappings", mapping, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return mappingId;
    }

    public static async Task RemoveMappingAsync(HttpClient provider, Guid mappingId)
    {
        using var response = await provider.DeleteAsync($"/__admin/mappings/{mappingId}", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
    }

    // Counts the POST /authorize requests in the provider's request log that carry this
    // Idempotency-Key. payments-api forwards the client's key, so this is the calls for one payment.
    public static Task<int> CountAuthorizeRequestsAsync(HttpClient provider, string idempotencyKey) =>
        CountRequestsAsync(provider, "/authorize", idempotencyKey);

    // Counts the POST /void requests that carry this Idempotency-Key.
    public static Task<int> CountVoidRequestsAsync(HttpClient provider, string idempotencyKey) =>
        CountRequestsAsync(provider, "/void", idempotencyKey);

    private static async Task<int> CountRequestsAsync(HttpClient provider, string path, string idempotencyKey)
    {
        using var log = JsonDocument.Parse(await provider.GetStringAsync("/__admin/requests", TestContext.Current.CancellationToken));
        return log.RootElement.EnumerateArray()
            .Select(entry => entry.GetProperty("Request"))
            .Count(request =>
                request.GetProperty("Path").GetString() == path
                && request.TryGetProperty("Headers", out var headers)
                && headers.TryGetProperty("Idempotency-Key", out var values)
                && values.EnumerateArray().Any(value => value.GetString() == idempotencyKey));
    }

    // Every POST /authorize request in the provider's request log, whatever its key.
    public static async Task<int> CountAllAuthorizeRequestsAsync(HttpClient provider)
    {
        using var log = JsonDocument.Parse(await provider.GetStringAsync("/__admin/requests", TestContext.Current.CancellationToken));
        return log.RootElement.EnumerateArray()
            .Count(entry => entry.GetProperty("Request").GetProperty("Path").GetString() == "/authorize");
    }
}
