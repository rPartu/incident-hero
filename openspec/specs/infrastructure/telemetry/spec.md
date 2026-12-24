# infrastructure/telemetry Specification

## Purpose

Makes sure every lab service emits telemetry that identifies it and joins up across service
calls, so a diagnosis can follow one request through the whole system.

## Requirements

### Requirement: Services identify themselves in telemetry
Every lab service SHALL emit logs, metrics and traces tagged with a stable service name:
`payments-api` and `ledger-api` for the services in this change.

#### Scenario: Service names on spans
- **WHEN** a payment is processed
- **THEN** its spans carry `service.name` values of `payments-api` and `ledger-api`

### Requirement: One trace per payment
Each payment request SHALL produce a single trace that contains the spans from payments-api and
from the ledger-api call it causes.

#### Scenario: Trace spans both services
- **WHEN** a client posts a valid payment
- **THEN** the collected telemetry contains one trace with a server span in payments-api, a client span for the ledger call, and a server span in ledger-api, all sharing one trace ID

### Requirement: Logs carry the trace ID
Log records written while handling a request SHALL carry that request's trace ID.

#### Scenario: Log linked to trace
- **WHEN** payments-api logs while handling a payment
- **THEN** the log record's trace ID matches the payment's trace

### Requirement: Database calls are traced
Database queries SHALL appear as spans in the trace of the request that caused them.

#### Scenario: Balance query span
- **WHEN** a client requests an account balance
- **THEN** the trace includes a database span for the balance query

### Requirement: Traces cross the broker
The trace of a payment SHALL continue through the message broker into the settlement-worker spans.

#### Scenario: End-to-end trace
- **WHEN** a payment is accepted and settled
- **THEN** one trace includes spans from payments-api, ledger-api and settlement-worker

### Requirement: Queryable telemetry
Logs, metrics and traces from every lab service SHALL be queryable by API over a time window.

#### Scenario: Logs by service and time
- **WHEN** a LogQL query asks for payments-api logs in the last 15 minutes
- **THEN** Loki returns them with their trace IDs

#### Scenario: Every service reaches Loki
- **WHEN** a payment is accepted and settled
- **THEN** Loki holds log lines from `payments-api`, `ledger-api` and `settlement-worker`

#### Scenario: Latency by service
- **WHEN** a PromQL query asks for p95 latency per service
- **THEN** Prometheus returns one series per service

#### Scenario: Trace by ID
- **WHEN** Tempo is asked for a trace ID taken from a log line
- **THEN** it returns the full trace

### Requirement: Services log business events
ledger-api and settlement-worker SHALL log what they did with each payment, with the payment ID in the message, so the logs can be searched by payment ID.

#### Scenario: Ledger entry logged
- **WHEN** a valid payment is posted
- **THEN** Loki holds a ledger-api log line containing the payment ID

#### Scenario: Settlement logged
- **WHEN** a payment is settled
- **THEN** Loki holds a settlement-worker log line containing the payment ID

#### Scenario: Unreadable message is distinct
- **WHEN** settlement-worker receives a message it cannot read
- **THEN** it logs an error that says the message is unreadable, separate from the warning for a failed ledger call
