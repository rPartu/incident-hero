using System.Diagnostics;

namespace IncidentHero.IntegrationTests;

// Checks the stubbed payment provider behaves as the lab relies on: it answers straight away
// by default, and a mapping posted to WireMock's admin API slows it down or makes it fail without a
// restart. This class gets its own AppHost, so changing the provider here can't affect other tests.
// Each test removes the mapping it adds, so the provider is back to its default for the next one.
public sealed class PaymentProviderTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Provider_authorises_straight_away_when_no_trigger_is_active()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);

        var stopwatch = Stopwatch.StartNew();
        using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"Took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task A_delay_mapping_slows_the_provider_without_a_restart()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 200, delayMilliseconds: 10_000);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(10), $"Took {stopwatch.Elapsed}.");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }
    }

    [Fact]
    public async Task An_error_mapping_makes_the_provider_fail_without_a_restart()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 503, delayMilliseconds: 0);
        try
        {
            using var response = await provider.PostAsync("/authorize", JsonContent.Create(new { }), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }
    }

    [Fact]
    public async Task A_void_succeeds_by_default_and_an_error_mapping_makes_it_fail()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);

        using (var response = await provider.PostAsync("/void", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var mappingId = await ProviderAdmin.AddVoidMappingAsync(provider, statusCode: 500);
        try
        {
            using var response = await provider.PostAsync("/void", content: null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        using (var response = await provider.PostAsync("/void", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }
}
