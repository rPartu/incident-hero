using System.Diagnostics;

namespace IncidentHero.Tests;

// Checks the stubbed payment provider does what scenario triggers rely on: it answers straight away
// by default, and a mapping posted to WireMock's admin API slows it down or makes it fail without a
// restart. This class gets its own AppHost, so changing the provider here can't affect other tests.
// Each test removes the mapping it adds, so the provider is back to its default for the next one.
public sealed class PaymentProviderTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    private static readonly TimeSpan ProviderStartTimeout = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task Provider_authorises_straight_away_when_no_trigger_is_active()
    {
        using var provider = await ProviderClient();

        var stopwatch = Stopwatch.StartNew();
        using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"Took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task A_delay_mapping_slows_the_provider_without_a_restart()
    {
        using var provider = await ProviderClient();
        var mappingId = await AddAuthorizeMapping(provider, statusCode: 200, delayMilliseconds: 10_000);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(10), $"Took {stopwatch.Elapsed}.");
        }
        finally
        {
            await provider.DeleteAsync($"/__admin/mappings/{mappingId}");
        }
    }

    [Fact]
    public async Task An_error_mapping_makes_the_provider_fail_without_a_restart()
    {
        using var provider = await ProviderClient();
        var mappingId = await AddAuthorizeMapping(provider, statusCode: 503, delayMilliseconds: 0);
        try
        {
            using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await provider.DeleteAsync($"/__admin/mappings/{mappingId}");
        }
    }

    private async Task<HttpClient> ProviderClient()
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("payment-provider").WaitAsync(ProviderStartTimeout);
        return fixture.App.CreateHttpClient("payment-provider");
    }

    // Adds a mapping for POST /authorize, the same way a scenario trigger does. Priority 1 beats the
    // AppHost's default stub (WireMock tries lower numbers first). Returns the mapping's ID so the
    // test can remove it.
    private static async Task<Guid> AddAuthorizeMapping(HttpClient provider, int statusCode, int delayMilliseconds)
    {
        var mappingId = Guid.NewGuid();
        var mapping = new
        {
            Guid = mappingId,
            Priority = 1,
            Request = new { Path = "/authorize", Methods = new[] { "POST" } },
            Response = new { StatusCode = statusCode, Delay = delayMilliseconds },
        };

        using var response = await provider.PostAsJsonAsync("/__admin/mappings", mapping);
        response.EnsureSuccessStatusCode();
        return mappingId;
    }
}
