# Tasks

## 1. LGTM stack

- [x] 1.1 Add the `grafana/otel-lgtm` container to the AppHost, pinned to a specific version tag from Docker Hub (not `latest`), and point every service's `OTEL_EXPORTER_OTLP_ENDPOINT` and `OTEL_EXPORTER_OTLP_PROTOCOL` at its collector's gRPC port, and verify the variables took effect on the resource (Aspire's own values are overwritten) and payments-api logs appear in Grafana's Loki explorer
- [x] 1.2 Expose RabbitMQ's Prometheus port to the collector and add a Prometheus receiver scraping its detailed queue metrics, and verify a PromQL query returns depth for the settlement and dead-letter queues
- [x] 1.3 Add a provisioned Grafana dashboard with request rate, error rate and p95 latency per service, plus settlement and dead-letter queue depth, and verify every panel shows data after a few posted payments

## 2. Saved queries and test

- [x] 2.1 Write `telemetry.http` with one LogQL query (payments-api logs, last 15 minutes), one PromQL query (p95 latency per service), one PromQL query (settlement queue depth) and one Tempo trace-by-ID request, and verify each returns data
- [x] 2.2 Add an integration test that posts a payment and polls Loki until a log line with its trace ID arrives (give up after a fixed timeout, such as 60 seconds, and fail with the last response), and verify it passes

## 3. Docs

- [x] 3.1 Update the README with the Grafana address and the saved queries file, and verify the address opens the dashboard

## 4. End-to-end check

- [x] 4.1 Take a trace ID from a Loki log line and verify it opens in Tempo; verify Loki has log lines from payments-api, ledger-api and settlement-worker; verify the PromQL query returns one series per service; stop settlement-worker, post payments and verify the settlement queue depth panel rises

## 5. Business-event logs

- [x] 5.1 Add `ILogger` lines to ledger-api's entry endpoints: Information when an entry is recorded or replayed (with the entry ID and account), Warning for the 409 conflict and for settle on an unknown entry, and verify each shows up in Loki with the payment ID
- [x] 5.2 Add `ILogger` lines to settlement-worker: Information when a payment settles, a separate Error for an unreadable message, and the `Redelivered` flag on the existing failure warning, and verify a posted payment and a malformed message each produce the right line in Loki
- [x] 5.3 Add an integration test that posts a payment and polls Loki until a ledger-api line and a settlement-worker line containing its payment ID arrive (same fixed timeout as the other Loki test), and verify it passes
