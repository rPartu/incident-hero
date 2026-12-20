namespace IncidentHero.IntegrationTests;

// Posts payments and checks their logs reach Loki, the same path as the saved queries in
// telemetry.http. The logs are what the runbooks, and later the agent, investigate with, so their
// text is asserted here on purpose.
public sealed class TelemetryTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Payment_logs_reach_loki_with_the_payments_trace_id()
    {
        // payments-api continues the trace named in the traceparent header, so the test knows the
        // trace ID without needing the services to return it.
        var traceId = Guid.NewGuid().ToString("N");
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var telemetry = Telemetry.Create(fixture);
        using var request = Payments.Request();
        request.Headers.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");

        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        // trace_id is structured metadata, not a stream label, so it is filtered after the selector.
        await telemetry.WaitForLogLineAsync($$"""{service_name="payments-api"} | trace_id="{{traceId}}" """);
    }

    [Fact]
    public async Task Ledger_and_settlement_log_the_payment_id()
    {
        using var payments = fixture.App.CreateHttpClient("payments-api");
        using var telemetry = Telemetry.Create(fixture);
        using var request = Payments.Request();

        using var response = await payments.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var paymentId = (await response.ReadPaymentAsync()).PaymentId;
        // Match the business-event messages, not the HTTP logging lines that also contain the ID.
        await telemetry.WaitForLogLineAsync($$"""{service_name="ledger-api"} |= "Entry {{paymentId}} recorded" """);
        await telemetry.WaitForLogLineAsync($$"""{service_name="settlement-worker"} |= "Payment {{paymentId}} settled" """);
    }
}
