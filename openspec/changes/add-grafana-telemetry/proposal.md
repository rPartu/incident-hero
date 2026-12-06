# Add Grafana telemetry

## Why
The Aspire dashboard is for humans in the moment; the agent needs telemetry it can query by API
over a time window. Loki, Prometheus and Tempo provide exactly that, and recording snapshots will
export from them.

## What Changes
- Grafana LGTM container (Grafana, Loki, Prometheus, Tempo, OpenTelemetry Collector) in the AppHost.
- Services send their telemetry to it instead of the Aspire dashboard, by environment variable only.
- The collector scrapes RabbitMQ's built-in Prometheus endpoint for per-queue depth, including the
  dead-letter queue. Services don't report queue depth themselves.
- One Grafana dashboard: request rate, error rate and p95 latency per service, and settlement and
  dead-letter queue depth.
- Business-event log lines in ledger-api and settlement-worker, carrying the payment ID, so the logs
  in Loki say what each service did and not only what HTTP traffic it saw.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `telemetry`: logs, metrics and traces queryable by API over a time window; services log business
  events with the payment ID.

## Impact

- AppHost: `grafana/otel-lgtm` container; every service's OTLP endpoint points at its collector; RabbitMQ's
  Prometheus port (15692) exposed to the collector, plus a collector config override that adds a
  Prometheus receiver.
- New files: a Grafana dashboard definition and a `.http` file of saved LogQL, PromQL and Tempo queries.
- ledger-api (`EntryEndpoints.cs`) and settlement-worker (`SettlementConsumer.cs`) gain `ILogger` calls.
- No new NuGet packages expected.

## Check
Query each backend by API: a LogQL query returns payment logs, a PromQL query returns p95 latency,
and a trace ID from those logs opens in Tempo. A PromQL query returns the settlement queue depth.
A LogQL query for a payment ID returns a log line from ledger-api and one from settlement-worker.

## Headline
Foundation for "evidence from telemetry" and for recorded snapshots.

## Out of scope
Load generation, alert rules, snapshot export.
