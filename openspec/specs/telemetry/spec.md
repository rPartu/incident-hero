# telemetry Specification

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
