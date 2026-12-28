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

// Pinned to a version, which WithManagementPlugin turns into the 4.4.2-management image. The
// settlement queue's delivery limit depends on the version: since RabbitMQ 4.3 only a reject
// counts toward it, not a nack.
var rabbitMq = builder.AddRabbitMQ("rabbitmq")
    .WithImageTag("4.4.2")
    .WithManagementPlugin();

// A label on the dev lab's broker, so tools outside the lab can find its container: Aspire gives
// containers random names, and test labs run the same image. Tests skip it, like the volume above.
if (!builder.Environment.IsEnvironment("Testing"))
{
    rabbitMq.WithContainerRuntimeArgs("--label", "incident-hero.lab=dev");
}

// Grafana, Loki, Prometheus, Tempo and an OpenTelemetry collector in one container. The services
// send their telemetry here instead of the Aspire dashboard (which still shows resource state, health
// and console output), so the agent can query it by API.
// Pinned to a version so an image upgrade can't silently change the collector config.
// The bind mounts add a collector receiver that scrapes RabbitMQ's queue depth (see
// grafana/otelcol-rabbitmq.yaml) and load one dashboard at startup (request rate, errors, latency
// and queue depth).
// Anonymous access as Admin means no login anywhere: fine because Aspire listens on port 3000 on
// localhost only. Don't copy this to a host other people can reach.
var grafana = builder.AddContainer("grafana", "grafana/otel-lgtm", "0.42.0")
    .WithHttpEndpoint(port: 3000, targetPort: 3000, name: "grafana")
    .WithEndpoint(targetPort: 4317, scheme: "http", name: "otlp")
    .WithBindMount("../../grafana/otelcol-rabbitmq.yaml", "/otel-lgtm/otelcol-rabbitmq.yaml", isReadOnly: true)
    .WithBindMount("../../grafana/dashboards.yaml", "/otel-lgtm/grafana/conf/provisioning/dashboards/incident-hero.yaml", isReadOnly: true)
    .WithBindMount("../../grafana/dashboards", "/otel-lgtm/incident-hero-dashboards", isReadOnly: true)
    .WithEnvironment("OTELCOL_EXTRA_ARGS", "--config=file:/otel-lgtm/otelcol-rabbitmq.yaml")
    .WithEnvironment("GF_AUTH_ANONYMOUS_ENABLED", "true")
    .WithEnvironment("GF_AUTH_ANONYMOUS_ORG_ROLE", "Admin")
    .WaitFor(rabbitMq);

// Grafana's MCP server: the query tools the incident agent uses to read logs, metrics and traces.
// The port is fixed because the agent runs outside the lab. It only gets read tools, for the three
// backends the lab has, and a log result is kept small because the agent's model has a short context.
var grafanaMcp = builder.AddContainer("grafana-mcp", "grafana/mcp-grafana", "2.10.0")
    .WithHttpEndpoint(port: 8000, targetPort: 8000, name: "mcp")
    .WithEnvironment("GRAFANA_URL", grafana.GetEndpoint("grafana"))
    .WithEnvironment("GRAFANA_USAGE_STATS", "disabled")
    .WithArgs("--transport", "streamable-http", "--address", "0.0.0.0:8000", "--disable-write",
        "--enabled-tools", "prometheus,loki,tempo", "--max-loki-response-bytes", "5000")
    .WaitFor(grafana);

// The server refuses requests addressed to any other host and port than its own, which keeps web pages
// from reaching it through the browser. Test labs get random ports, so there it accepts any.
if (builder.Environment.IsEnvironment("Testing"))
{
    grafanaMcp.WithArgs("--allowed-hosts", "*");
}

// Stand-in for a third-party payment provider. The port is fixed so tools outside the lab can change
// its behaviour through WireMock's admin API; the default stub's low priority lets those mappings win.
// Like a real third party, it sends no telemetry.
const int providerPort = 9091;
const int defaultStubPriority = 100;
var provider = builder.AddWireMock("payment-provider", providerPort)
    .WithImageTag("2.36.0")
    .WithApiMappingBuilder(async api =>
    {
        api.Given(mapping => mapping
            .WithPriority(defaultStubPriority)
            .WithRequest(request => request.UsingPost().WithPath("/authorize"))
            .WithResponse(response => response.WithStatusCode(200).WithBodyAsJson(new { authorized = true })));
        api.Given(mapping => mapping
            .WithPriority(defaultStubPriority)
            .WithRequest(request => request.UsingPost().WithPath("/void"))
            .WithResponse(response => response.WithStatusCode(200).WithBodyAsJson(new { voided = true })));
        await api.BuildAndPostAsync();
    });

// Overrides the OTLP endpoint Aspire sets for each project (its own dashboard). The collector
// listens for gRPC on 4317, so the protocol is set to match.
// The service waits for Grafana: a service that starts exporting before the collector is up can
// lose its logs for good, which is what happens when the otel-lgtm image still has to be pulled
// (on a fresh CI runner, for one).
void SendTelemetryToGrafana<T>(IResourceBuilder<T> service) where T : IResourceWithEnvironment, IResourceWithWaitSupport
{
    service.WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", grafana.GetEndpoint("otlp"))
        .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "grpc")
        .WaitFor(grafana);
}

// The resource names below become service.name in all telemetry. Recorded snapshots and lessons
// depend on them, so don't rename them.
var ledger = builder.AddDotnetProject("ledger-api", "../LedgerApi/LedgerApi.csproj")
    .WithReference(ledgerDb)
    .WaitFor(ledgerDb);

// WithReference injects ledger-api's address into payments-api's configuration, which is what
// service discovery resolves "https+http://ledger-api" from.
var payments = builder.AddDotnetProject("payments-api", "../PaymentsApi/PaymentsApi.csproj")
    .WithReference(ledger)
    .WithReference(provider)
    .WaitFor(provider)
    .WithReference(rabbitMq)
    .WaitFor(rabbitMq);

var settlement = builder.AddDotnetProject("settlement-worker", "../SettlementWorker/SettlementWorker.csproj")
    .WithReference(ledger)
    .WithReference(rabbitMq)
    .WaitFor(rabbitMq);

SendTelemetryToGrafana(ledger);
SendTelemetryToGrafana(payments);
SendTelemetryToGrafana(settlement);

// Steady payment traffic, so there is always a healthy baseline to compare a fault against.
// Skipped in tests, which would otherwise get this traffic on top of their own.
if (!builder.Environment.IsEnvironment("Testing"))
{
    const int paymentsPerSecond = 20;
    const int accountCount = 50;

    var loadGenerator = builder.AddDotnetProject("load-generator", "../LoadGenerator/LoadGenerator.csproj")
        .WithReference(payments)
        .WaitFor(payments)
        .WithEnvironment("Load__PaymentsPerSecond", paymentsPerSecond.ToString())
        .WithEnvironment("Load__AccountCount", accountCount.ToString());

    SendTelemetryToGrafana(loadGenerator);
}

builder.Build().Run();
