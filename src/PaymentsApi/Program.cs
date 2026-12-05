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

// Logs each request and response, bodies included, as one log record so they show up under
// Structured logs in the Aspire dashboard. Fine for the local lab; not something to keep in production.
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
