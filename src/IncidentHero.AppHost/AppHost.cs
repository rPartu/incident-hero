var builder = DistributedApplication.CreateBuilder(args);

// Named volume so the data survives an AppHost restart; see README for the command that wipes it.
var ledgerDb = builder.AddPostgres("postgres")
    .WithDataVolume("incident-hero-ledgerdb-data")
    .AddDatabase("ledgerdb");

// The resource names below become service.name in all telemetry. Recorded snapshots and lessons
// depend on them, so don't rename them.
var ledger = builder.AddDotnetProject("ledger-api", "../LedgerApi/LedgerApi.csproj")
    .WithReference(ledgerDb)
    .WaitFor(ledgerDb);

// WithReference injects ledger-api's address into payments-api's configuration, which is what
// service discovery resolves "https+http://ledger-api" from.
builder.AddDotnetProject("payments-api", "../PaymentsApi/PaymentsApi.csproj")
    .WithReference(ledger);

builder.Build().Run();
