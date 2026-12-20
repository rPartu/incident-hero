using System.Text.Json;

namespace IncidentHero.IntegrationTests;

// Posts payments and checks their logs reach Loki, the same path as the saved queries in telemetry.http.
public sealed class TelemetryTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    private static readonly TimeSpan LokiTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Payment_logs_reach_loki_with_the_payments_trace_id()
    {
        // payments-api continues the trace named in the traceparent header, so the test knows the
        // trace ID without needing the services to return it.
        var traceId = Guid.NewGuid().ToString("N");
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var request = PaymentRequest();
        request.Headers.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");
        using var response = await payments.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        // trace_id is structured metadata, not a stream label, so it is filtered after the selector.
        await WaitForLogLine($$"""{service_name="payments-api"} | trace_id="{{traceId}}" """);
    }

    [Fact]
    public async Task Ledger_and_settlement_log_the_payment_id()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var request = PaymentRequest();
        using var response = await payments.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = await response.Content.ReadFromJsonAsync<PaymentResponse>();

        // Match the business-event messages, not the HTTP logging lines that also contain the ID.
        await WaitForLogLine($$"""{service_name="ledger-api"} |= "Entry {{payment!.PaymentId}} recorded" """);
        await WaitForLogLine($$"""{service_name="settlement-worker"} |= "Payment {{payment.PaymentId}} settled" """);
    }

    private static HttpRequestMessage PaymentRequest() =>
        new(HttpMethod.Post, "/payments")
        {
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
            Content = JsonContent.Create(new { accountId = $"acc-{Guid.NewGuid()}", amountMinor = 500, currency = "GBP" }),
        };

    // Telemetry is exported in batches and takes a moment to land in Loki, so poll until the query
    // returns a line.
    private async Task WaitForLogLine(string logQl)
    {
        using var grafana = fixture.App.CreateHttpClient("grafana", "grafana");
        var url = $"/api/datasources/proxy/uid/loki/loki/api/v1/query_range?query={Uri.EscapeDataString(logQl)}&since=15m";

        var lastResponse = string.Empty;
        var deadline = DateTime.UtcNow + LokiTimeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var lokiResponse = await grafana.GetAsync(url);
                lastResponse = await lokiResponse.Content.ReadAsStringAsync();
                if (lokiResponse.IsSuccessStatusCode && HasStreams(lastResponse))
                {
                    return;
                }
            }
            catch (HttpRequestException ex)
            {
                // Grafana can still be starting: the fixture only waits for the services.
                lastResponse = ex.Message;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        Assert.Fail($"No log line for {logQl} reached Loki within {LokiTimeout.TotalSeconds}s. Last response: {lastResponse[..Math.Min(lastResponse.Length, 500)]}");
    }

    private static bool HasStreams(string lokiResponse)
    {
        using var json = JsonDocument.Parse(lokiResponse);
        return json.RootElement.GetProperty("data").GetProperty("result").GetArrayLength() > 0;
    }

    private sealed record PaymentResponse(Guid PaymentId);
}
