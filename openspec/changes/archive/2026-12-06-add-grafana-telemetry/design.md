# Design: Add Grafana telemetry

## Context
Telemetry goes only to the Aspire dashboard. See proposal.md for why the agent needs queryable backends.

## Goals / Non-Goals
- Goals: logs, metrics and traces queryable by API over a time window.
- Non-Goals: alert rules, long retention, production-grade Grafana setup.

## Decisions
- **The single `grafana/otel-lgtm` container** (Grafana, Loki, Prometheus, Tempo and a collector): one resource in the AppHost, enough for a lab. Alternative: separate containers per backend. Rejected as four resources and their wiring for no gain at lab scale.
- **Services send telemetry to Grafana only.** The AppHost points each project's `OTEL_EXPORTER_OTLP_ENDPOINT` at the LGTM collector, so ServiceDefaults doesn't change. The Aspire dashboard still shows resources, health and console logs. Alternative: export to both. Rejected because the OpenTelemetry SDK's one-line `UseOtlpExporter()` takes a single endpoint, so a second destination means a separate exporter per signal in ServiceDefaults, and two places to look for the same trace.
- **Queue depth by scraping RabbitMQ, not from the worker.** RabbitMQ ships the `rabbitmq_prometheus` plugin; the collector's Prometheus receiver scrapes `/metrics/detailed?family=queue_coarse_metrics` for per-queue message counts. Alternative: settlement-worker reports a queue-depth gauge. Rejected because a stopped or stuck worker would stop reporting exactly when the backlog grows.
- **Business-event logs with plain `ILogger<T>`.** payments-api already logs what it did; ledger-api logs nothing of its own and settlement-worker logs only failures. Each gets a few structured lines carrying the payment ID (entry recorded or replayed, conflict, settled, settle failed), using standard `ILogger` message templates so the fields are queryable in Loki. An unreadable message is logged separately from a failed ledger call, so a poison message doesn't look like a ledger outage. Alternatives: `LoggerMessage` source generators (rejected: more code for no gain at lab scale), a logging middleware (rejected: it would only see HTTP, which HTTP logging already covers). Nothing is logged that isn't already in the request bodies.
- **Hand-written queries saved in the repo** (`.http` file), so the agent's tools later have tested queries to start from. Alternative: queries only inside dashboard panels. Rejected because they can't be run or reviewed on their own.

## Under the hood
- **OTLP**: one protocol for logs, metrics and traces; services send to a collector, which forwards
  each signal to the right backend. The OpenTelemetry SDK reads its destination from the
  `OTEL_EXPORTER_OTLP_ENDPOINT` environment variable, which is why changing it in the AppHost is enough. The AppHost uses `AddDotnetProject`, which sets Aspire's own
  OTLP environment variables; the assumption is that a later `WithEnvironment` overwrites them
  (callbacks run in the order added). Task 1.1 verifies this, by checking the variables on the
  resource in the Aspire dashboard, before anything else depends on it. Aspire also sets `OTEL_EXPORTER_OTLP_PROTOCOL`, so the
  override sets that too, to match the collector port (gRPC on 4317).
- **Loki** stores logs indexed by labels only (service, level), and searches the text at query time.
- **Prometheus** stores numeric time series; p95 latency comes from histogram buckets, not from
  individual requests.
- **Tempo** stores traces by trace ID; logs carry the trace ID, which is what links the three signals.
- **Pull vs push metrics**: services push OTLP to the collector; RabbitMQ is pulled, the collector
  scraping its HTTP endpoint on an interval. The default `/metrics` endpoint aggregates across
  queues, so per-queue depth needs the detailed endpoint.
- **Query APIs** (LogQL, PromQL, Tempo's HTTP API): these are what the agent's telemetry tools will call,
  so learn them by hand first.

## Risks / Trade-offs
- [`AppHostFixture` starts the whole AppHost, so every test run now also pulls and starts the LGTM container, which is slower and heavier] → accepted: only the Loki test needs Grafana, and it polls with a timeout. If startup grows painful, give the fixture a way to skip Grafana.
- [The all-in-one image isn't tuned for heavy load] → the lab's load is small; switch to separate containers only if queries slow down.
- [Traces and structured logs leave the Aspire dashboard] → Grafana shows the same data with queries the agent will use; the dashboard keeps resource state and console output.
- [Overriding the LGTM image's collector config drifts from its default on image upgrades] → pin the image to a specific version tag (never `latest`), chosen from Docker Hub's tag list when Task 1.1 is done, and copy that version's default collector config as the starting point, adding only the Prometheus receiver.
