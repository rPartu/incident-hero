using Aspire.Hosting;

namespace IncidentHero.IntegrationTests.Support;

// Starts the real AppHost (payments-api, ledger-api and settlement-worker) once and shares it with
// every test in a class, because starting it takes several seconds.
public sealed class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);

    public DistributedApplication App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // "Testing" tells AppHost.cs to skip the dev Postgres volume, so each run gets a fresh,
        // disposable one instead of growing the shared dev data forever.
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.IncidentHero_AppHost>(["--environment=Testing"]);
        App = await appHost.BuildAsync().WaitAsync(StartTimeout);
        await App.StartAsync().WaitAsync(StartTimeout);

        await App.ResourceNotifications.WaitForResourceHealthyAsync("ledger-api").WaitAsync(StartTimeout);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("payments-api").WaitAsync(StartTimeout);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("settlement-worker").WaitAsync(StartTimeout);
    }

    public async Task DisposeAsync() => await App.DisposeAsync();
}
