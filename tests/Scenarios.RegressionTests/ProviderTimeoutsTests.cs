// ANSWER-KEY-CANARY 7260b2f0-f7fa-4163-af50-087c7ca337cf
using System.Diagnostics;

namespace Scenarios.RegressionTests;

// The provider-timeouts scenario's regression test, and a check that the fault leaves the evidence
// its answer key (and later the agent) relies on. Both slow the stubbed provider down to 10 s per call,
// the same way the scenario's trigger does. This class gets its own AppHost, so the slow provider
// can't reach other test classes' payments.
[Trait("Scenario", "provider-timeouts")]
public sealed class ProviderTimeoutsTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    private const int ProviderDelayMilliseconds = 10_000;
    private static readonly TimeSpan PaymentBudget = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TimingMargin = TimeSpan.FromSeconds(1);
    // How long the test waits for the slow-provider payment. Only that payment is capped: a lab that
    // has just started (a busy CI runner starting several labs at once) can take longer than this
    // over its warm-up payment.
    private static readonly TimeSpan PaymentWait = TimeSpan.FromSeconds(10);

    // The regression test. With the scenario's defect (long timeouts, more retries) payments-api holds
    // the request open for up to a minute and calls the provider up to 6 times, so this fails.
    [Fact]
    public async Task Slow_provider_fails_the_payment_within_3_seconds_with_at_most_3_calls()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        var idempotencyKey = Guid.NewGuid().ToString();
        var accountId = Payments.NewAccountId();

        // One normal payment first, so the timing below measures the provider budget, not
        // payments-api's first request (cold code paths, new connections, service discovery).
        using (var warmUp = await payments.SendAsync(Payments.Request(), TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, warmUp.StatusCode);
        }

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 200, ProviderDelayMilliseconds);
        try
        {
            using var request = Payments.Request(accountId, idempotencyKey: idempotencyKey);
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            wait.CancelAfter(PaymentWait);
            var stopwatch = Stopwatch.StartNew();
            HttpResponseMessage response;
            try
            {
                response = await payments.SendAsync(request, wait.Token);
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                Assert.Fail($"payments-api did not answer within {PaymentWait.TotalSeconds} s: it is waiting on the slow provider instead of failing fast.");
                return;
            }

            using (response)
            {
                Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
                Assert.True(stopwatch.Elapsed <= PaymentBudget + TimingMargin, $"Took {stopwatch.Elapsed}.");
            }

            // WireMock logs a request only once it has answered it, after the delay.
            await Task.Delay(TimeSpan.FromMilliseconds(ProviderDelayMilliseconds) + TimingMargin, TestContext.Current.CancellationToken);
            var calls = await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey);
            Assert.InRange(calls, 1, 3);

            var balance = await ledger.GetBalanceAsync(accountId);
            Assert.False(balance.Balances.ContainsKey("GBP"), "The failed payment reached the ledger.");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }
    }

    // The evidence: one client span per attempt in the payment's trace, and the resilience handler's
    // retry and timeout events in payments-api's logs.
    [Fact]
    public async Task Slow_provider_calls_show_in_the_payments_trace_and_logs()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        var traceId = Guid.NewGuid().ToString("N");

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 200, ProviderDelayMilliseconds);
        try
        {
            using var request = Payments.Request();
            request.Headers.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");
            using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        using var telemetry = Telemetry.Create(fixture);
        await telemetry.WaitForClientSpansAsync(traceId, "/authorize", count: 3);
        foreach (var eventName in new[] { "OnRetry", "OnTimeout" })
        {
            await telemetry.WaitForLogLineAsync($$"""{service_name="payments-api"} | trace_id="{{traceId}}" |= "{{eventName}}" """);
        }
    }
}
