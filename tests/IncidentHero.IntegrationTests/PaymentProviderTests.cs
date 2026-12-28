using System.Diagnostics;

namespace IncidentHero.IntegrationTests;

// Checks our stubbed payment provider answers straight away by default, with no mapping added.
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
}
