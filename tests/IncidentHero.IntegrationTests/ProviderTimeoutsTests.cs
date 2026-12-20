using System.Diagnostics;
using System.Text.Json;

namespace IncidentHero.IntegrationTests;

// The provider-timeouts scenario's regression test, and a check that the fault leaves the evidence
// its runbook (and later the agent) relies on. Both slow the stubbed provider down to 10 s per call,
// the same way the scenario's trigger does. This class gets its own AppHost, so the slow provider
// can't reach other test classes' payments.
public sealed class ProviderTimeoutsTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    private const int ProviderDelayMilliseconds = 10_000;
    private static readonly TimeSpan PaymentBudget = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TimingMargin = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TelemetryTimeout = TimeSpan.FromSeconds(60);

    // The regression test. With the scenario's defect (long timeouts, more retries) payments-api holds
    // the request open for up to a minute and calls the provider up to 6 times, so this fails.
    [Fact]
    public async Task Slow_provider_fails_the_payment_within_3_seconds_with_at_most_3_calls()
    {
        using var provider = await ProviderAdmin.CreateClientAsync(fixture);
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var ledger = fixture.App.CreateHttpClient("ledger-api");
        payments.Timeout = TimeSpan.FromSeconds(10);
        var idempotencyKey = Guid.NewGuid().ToString();
        var accountId = $"acc-{Guid.NewGuid()}";

        // One normal payment first, so the timing below measures the provider budget, not
        // payments-api's first request (cold code paths, new connections, service discovery).
        using (var warmUp = await payments.SendAsync(PaymentRequest(Guid.NewGuid().ToString())))
        {
            Assert.Equal(HttpStatusCode.Created, warmUp.StatusCode);
        }

        var mappingId = await ProviderAdmin.AddAuthorizeMappingAsync(provider, statusCode: 200, ProviderDelayMilliseconds);
        try
        {
            using var request = PaymentRequest(idempotencyKey, accountId);
            var stopwatch = Stopwatch.StartNew();
            HttpResponseMessage response;
            try
            {
                response = await payments.SendAsync(request);
            }
            catch (TaskCanceledException)
            {
                Assert.Fail($"payments-api did not answer within {payments.Timeout.TotalSeconds} s: it is waiting on the slow provider instead of failing fast.");
                return;
            }

            using (response)
            {
                Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
                Assert.True(stopwatch.Elapsed <= PaymentBudget + TimingMargin, $"Took {stopwatch.Elapsed}.");
            }

            // WireMock logs a request only once it has answered it, after the delay.
            await Task.Delay(TimeSpan.FromMilliseconds(ProviderDelayMilliseconds) + TimingMargin);
            var calls = await ProviderAdmin.CountAuthorizeRequestsAsync(provider, idempotencyKey);
            Assert.InRange(calls, 1, 3);

            var balance = await ledger.GetFromJsonAsync<BalanceResponse>($"/accounts/{accountId}/balance");
            Assert.False(balance!.Balances.ContainsKey("GBP"), "The failed payment reached the ledger.");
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
            using var request = PaymentRequest(Guid.NewGuid().ToString());
            request.Headers.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");
            using var response = await payments.SendAsync(request);
            Assert.True((int)response.StatusCode >= 500, $"Got {response.StatusCode}.");
        }
        finally
        {
            await ProviderAdmin.RemoveMappingAsync(provider, mappingId);
        }

        using var grafana = fixture.App.CreateHttpClient("grafana", "grafana");
        await WaitFor(
            "3 client spans to the provider in the payment's trace",
            async () => CountProviderClientSpans(await GetOrEmpty(grafana, $"/api/datasources/proxy/uid/tempo/api/traces/{traceId}")) == 3);

        foreach (var eventName in new[] { "OnRetry", "OnTimeout" })
        {
            var logQl = $$"""{service_name="payments-api"} | trace_id="{{traceId}}" |= "{{eventName}}" """;
            await WaitFor(
                $"a payments-api log line with {eventName}",
                async () => HasLokiLines(await GetOrEmpty(grafana, $"/api/datasources/proxy/uid/loki/loki/api/v1/query_range?query={Uri.EscapeDataString(logQl)}&since=15m")));
        }
    }

    private static HttpRequestMessage PaymentRequest(string idempotencyKey, string? accountId = null) =>
        new(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", idempotencyKey } },
            Content = JsonContent.Create(new { accountId = accountId ?? $"acc-{Guid.NewGuid()}", amountMinor = 500, currency = "GBP" }),
        };

    private sealed record BalanceResponse(string AccountId, Dictionary<string, long> Balances);

    // Telemetry is exported in batches, so poll until it lands.
    private static async Task WaitFor(string what, Func<Task<bool>> check)
    {
        var deadline = DateTime.UtcNow + TelemetryTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await check())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        Assert.Fail($"No {what} within {TelemetryTimeout.TotalSeconds} s.");
    }

    // Grafana can still be starting, and Tempo answers 404 until the trace arrives.
    private static async Task<string> GetOrEmpty(HttpClient grafana, string url)
    {
        try
        {
            using var response = await grafana.GetAsync(url);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : "{}";
        }
        catch (HttpRequestException)
        {
            return "{}";
        }
    }

    // Counts client spans whose attributes mention /authorize, wherever they sit in Tempo's response.
    private static int CountProviderClientSpans(string tempoTrace)
    {
        using var json = JsonDocument.Parse(tempoTrace);
        return Spans(json.RootElement).Count(span =>
            span.TryGetProperty("kind", out var kind) && kind.GetString() == "SPAN_KIND_CLIENT"
            && span.TryGetProperty("attributes", out var attributes)
            && attributes.GetRawText().Contains("/authorize", StringComparison.Ordinal));
    }

    private static IEnumerable<JsonElement> Spans(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("spanId", out _))
            {
                yield return element;
            }

            foreach (var property in element.EnumerateObject())
            {
                foreach (var span in Spans(property.Value))
                {
                    yield return span;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var span in Spans(item))
                {
                    yield return span;
                }
            }
        }
    }

    private static bool HasLokiLines(string lokiResponse)
    {
        using var json = JsonDocument.Parse(lokiResponse);
        return json.RootElement.TryGetProperty("data", out var data)
            && data.GetProperty("result").GetArrayLength() > 0;
    }
}
