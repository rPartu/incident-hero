# Spec Delta

## ADDED Requirements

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
