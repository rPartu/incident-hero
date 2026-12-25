using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IncidentHero.IntegrationTests.Support;

// Starts the real AppHost (payments-api, ledger-api and settlement-worker) once and shares it with
// every test that uses it, because starting it takes several seconds. Test classes that only read
// from the lab share one through SharedLab; a class that changes the stubbed provider gets its own.
public sealed class AppHostFixture : IAsyncLifetime
{
    // Long enough for a first run on a machine with no images cached, such as a CI runner: starting
    // the lab then includes pulling its container images (several GB, most of it Grafana's), while
    // the other test classes' labs start at the same time. It is only there so a broken lab fails
    // the tests rather than hanging them.
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan ReconcilerInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ReconcilerPendingCutoff = TimeSpan.FromSeconds(10);

    public DistributedApplication App { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // "Testing" tells AppHost.cs to skip the dev Postgres volume, so each run gets a fresh,
        // disposable one instead of growing the shared dev data forever.
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.IncidentHero_AppHost>(["--environment=Testing"]);

        // The reconciler runs far more often than in the lab, so its tests don't wait 90 s. The
        // cut-off stays above the provider's 3 s budget, so a payment still in flight is never voided.
        appHost.CreateResourceBuilder<IResourceWithEnvironment>("payments-api")
            .WithEnvironment("Reconciliation__Interval", ReconcilerInterval.ToString())
            .WithEnvironment("Reconciliation__PendingCutoff", ReconcilerPendingCutoff.ToString())
            // Aspire exports metrics every second only in Development; the default minute would let
            // an orphan's few seconds as pending pass between two exports.
            .WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "1000");
        App = await appHost.BuildAsync().WaitAsync(StartTimeout);
        await App.StartAsync().WaitAsync(StartTimeout);

        await App.ResourceNotifications.WaitForResourceHealthyAsync("ledger-api").WaitAsync(StartTimeout);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("payments-api").WaitAsync(StartTimeout);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("settlement-worker").WaitAsync(StartTimeout);
    }

    public ValueTask DisposeAsync() => App.DisposeAsync();
}
