using Microsoft.AspNetCore.HttpLogging;
using PaymentsApi.Clients;
using PaymentsApi.Endpoints;
using PaymentsApi.Messaging;
using PaymentsApi.PendingPayments;
using RabbitMQ.Client;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.Services.AddOpenApi();
builder.AddRabbitMQClient("rabbitmq");

// Logs each request and response, bodies included, as one log record so they show up as
// log lines in Grafana. Fine for the local lab; not something to keep in production.
builder.Services.AddHttpLogging(o =>
{
    o.LoggingFields = HttpLoggingFields.RequestPropertiesAndHeaders | HttpLoggingFields.RequestBody
                    | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.ResponseBody;
    o.RequestHeaders.Add("Idempotency-Key");
    o.CombineLogs = true;
});

// "https+http://ledger-api" is a service discovery name, not a real host: it resolves to the
// address the AppHost injects for ledger-api, preferring https.
builder.Services.AddHttpClient<LedgerClient>(client => client.BaseAddress = new Uri("https+http://ledger-api"));

// The voider polls ledger-api every few seconds even when nothing needs voiding. Its client logs
// nothing per request, so the polling can't push the payments' own log lines out of view; the
// voider logs its voids and failures itself. It needs no retries either: a run that fails is simply
// run again at the next tick.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental.
builder.Services.AddHttpClient(PendingPaymentVoider.LedgerHttpClientName, client => client.BaseAddress = new Uri("https+http://ledger-api"))
    .RemoveAllLoggers()
    .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

// ServiceDefaults gives every client a resilience handler with shared options, so this client
// removes it before adding its own; otherwise the two pipelines stack and their retries multiply.
// The 100 ms retry delay lets all 3 attempts fit in the 3 s budget.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental.
builder.Services.AddHttpClient<ProviderClient>(client => client.BaseAddress = new Uri("https+http://payment-provider"))
    .RemoveAllResilienceHandlers()
    .AddStandardResilienceHandler(options =>
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(1);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(3);
        options.Retry.MaxRetryAttempts = 2;
        options.Retry.Delay = TimeSpan.FromMilliseconds(100);
    });
#pragma warning restore EXTEXP0001

// Voids payments that stopped partway; see PendingPaymentVoider. Its gauge is exported with the other metrics.
builder.Services.Configure<PendingPaymentVoiderOptions>(builder.Configuration.GetSection("PendingPaymentVoider"));
builder.Services.AddSingleton<UnfinishedEntriesGauge>();
builder.Services.AddHostedService<PendingPaymentVoider>();
builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(UnfinishedEntriesGauge.MeterName));

var app = builder.Build();

await SettlementTopology.DeclareAsync(app.Services.GetRequiredService<IConnection>());

app.UseHttpLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDefaultEndpoints();
app.MapPaymentEndpoints();

app.Run();
