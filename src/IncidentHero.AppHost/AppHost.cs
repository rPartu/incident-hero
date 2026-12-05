using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Named volume so the data survives an AppHost restart; see README for the command that wipes it.
// Tests run with the "Testing" environment and skip it, so each test run gets an anonymous volume
// that's discarded with the container instead of growing the shared dev data forever.
var postgres = builder.AddPostgres("postgres");
if (!builder.Environment.IsEnvironment("Testing"))
{
    postgres.WithDataVolume("incident-hero-ledgerdb-data");
}

var ledgerDb = postgres.AddDatabase("ledgerdb");

var rabbitMq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin();

// The resource names below become service.name in all telemetry. Recorded snapshots and lessons
// depend on them, so don't rename them.
var ledger = builder.AddDotnetProject("ledger-api", "../LedgerApi/LedgerApi.csproj")
    .WithReference(ledgerDb)
    .WaitFor(ledgerDb);

// WithReference injects ledger-api's address into payments-api's configuration, which is what
// service discovery resolves "https+http://ledger-api" from.
builder.AddDotnetProject("payments-api", "../PaymentsApi/PaymentsApi.csproj")
    .WithReference(ledger)
    .WithReference(rabbitMq)
    .WaitFor(rabbitMq);

builder.AddDotnetProject("settlement-worker", "../SettlementWorker/SettlementWorker.csproj")
    .WithReference(ledger)
    .WithReference(rabbitMq)
    .WaitFor(rabbitMq);

builder.Build().Run();
