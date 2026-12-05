# Add settlement messaging

## Why
Consumer lag and poison messages are event-driven faults; they need a real broker with real
redelivery and dead-lettering.

## What Changes
- RabbitMQ container in the AppHost, with the management UI.
- payments-api publishes a `PaymentAccepted` event after the ledger call.
- New `settlement-worker` consumes the events and marks payments settled in the ledger.
- ledger-api gains a settlement status on entries and an endpoint to mark a payment settled.
- A dead-letter exchange and queue, with a delivery limit on the settlement queue.

## Capabilities

### New Capabilities

- `settlement`: asynchronous settlement of accepted payments, and dead-lettering of messages that keep failing.

### Modified Capabilities

- `ledger`: entries can be marked settled and report their settlement status.
- `telemetry`: traces continue through the broker into settlement-worker.

## Impact

- payments-api: publishes `PaymentAccepted` after the ledger call.
- ledger-api: settlement status on entries, a settle endpoint and a migration for the new column.
- New project: `SettlementWorker`.
- AppHost: RabbitMQ container with the management UI.
- New dependencies: Aspire RabbitMQ hosting and client integration (RabbitMQ.Client).

## Check
Post a payment and watch it settle; publish a malformed message by hand from the management UI and
see it land in the dead-letter queue after the delivery limit. The payment trace continues into the worker.

## Headline
Enables the consumer-lag and poison-message scenarios.

## Out of scope
Grafana, load, fault scenarios.
