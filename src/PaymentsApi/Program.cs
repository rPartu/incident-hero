using Microsoft.AspNetCore.HttpLogging;
using PaymentsApi.Clients;
using PaymentsApi.Endpoints;
using PaymentsApi.Messaging;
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

// The payment provider is a third party that can be slow, so it gets its own time budget: a
// payment fails within 3 s rather than holding the request open, and makes at most 3 calls, so
// retries can't pile up on a struggling provider. The 100 ms retry delay is what lets all 3 attempts
// fit in the budget; the default backoff (about 2 s) would leave room for only one.
// ServiceDefaults gives every client a standard resilience handler that reads one shared set of
// options, so this client removes it and adds its own. Adding a second one instead would stack two
// pipelines and multiply the retries. RemoveAllResilienceHandlers is marked experimental.
#pragma warning disable EXTEXP0001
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
