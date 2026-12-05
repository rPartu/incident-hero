using LedgerApi.Data;
using LedgerApi.Endpoints;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.Services.AddOpenApi();

// Logs each request and response, bodies included, as one log record so they show up under
// Structured logs in the Aspire dashboard. Fine for the local lab; not something to keep in production.
builder.Services.AddHttpLogging(o =>
{
    o.LoggingFields = HttpLoggingFields.RequestPropertiesAndHeaders | HttpLoggingFields.RequestBody
                    | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.ResponseBody;
    o.RequestHeaders.Add("Idempotency-Key");
    o.CombineLogs = true;
});
builder.AddNpgsqlDbContext<LedgerDbContext>("ledgerdb");
builder.Services.AddScoped<ILedgerStore, EfLedgerStore>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LedgerDbContext>().Database.MigrateAsync();
}

app.UseHttpLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDefaultEndpoints();
app.MapEntryEndpoints();
app.MapBalanceEndpoints();

app.Run();
