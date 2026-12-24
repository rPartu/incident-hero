namespace IncidentHero.IntegrationTests.Support;

// Polls until something the lab does asynchronously has happened: a payment settling, a message
// reaching the dead-letter queue, telemetry landing in Grafana. Fails the test, naming what it waited
// for, if the deadline passes first. Every test waits through here, so they all wait the same way.
// Like the other helpers here, it stops early if the test run is cancelled.
public static class Eventually
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);

    public static async Task UntilAsync(string what, Func<Task<bool>> check, TimeSpan? timeout = null, TimeSpan? interval = null)
    {
        var deadline = timeout ?? DefaultTimeout;
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.Elapsed < deadline)
        {
            if (await check())
            {
                return;
            }

            await Task.Delay(interval ?? DefaultInterval, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"Waited {deadline.TotalSeconds} s for {what}, and it didn't happen.");
    }

    // Polls until poll returns a value, and returns it.
    public static async Task<T> UntilAsync<T>(string what, Func<Task<T?>> poll, TimeSpan? timeout = null, TimeSpan? interval = null)
        where T : class
    {
        T? result = null;
        await UntilAsync(what, async () => (result = await poll()) is not null, timeout, interval);
        return result!;
    }
}
