using System.Text;

namespace ScenarioHarness.Triggers;

// Posts a WireMock mapping to the stubbed payment provider's admin API, which changes how the
// provider answers until the lab restarts. A mapping with a fixed ID replaces itself when posted
// again, so triggering twice doesn't stack two mappings.
public sealed class WireMockTrigger(IHttpClientFactory httpClientFactory) : ITrigger
{
    public const string HttpClientName = "wiremock-admin";

    // The provider's fixed port in the lab, set in the AppHost.
    public static readonly Uri AdminAddress = new("http://localhost:9091");

    public string FileName => "wiremock.json";

    public async Task<string> TriggerAsync(string path, CancellationToken cancellationToken)
    {
        var mapping = await File.ReadAllTextAsync(path, cancellationToken);
        var http = httpClientFactory.CreateClient(HttpClientName);
        using var content = new StringContent(mapping, Encoding.UTF8, "application/json");
        try
        {
            using var response = await http.PostAsync("/__admin/mappings", content, cancellationToken);
            response.EnsureSuccessStatusCode();
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            throw new HarnessException(
                $"The lab isn't running (nothing answers on {http.BaseAddress}). Start it first, from the scenario worktree.");
        }

        return $"posted {FileName} to the payment provider at {http.BaseAddress}. It lasts until the lab restarts.";
    }
}
