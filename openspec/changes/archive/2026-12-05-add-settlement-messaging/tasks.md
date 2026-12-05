# Tasks

## 1. Broker and ledger settlement (Sat 28 Nov, second half, about 1 h)

- [x] 1.1 Add RabbitMQ with the management UI to the AppHost and declare the `settlement` quorum queue (delivery limit 5) and the dead-letter exchange and `settlement-dead-letter` queue at startup in both services, and verify they appear in the management UI
- [x] 1.2 Add a settlement status to ledger entries (with a migration) and an endpoint to mark a payment settled that is idempotent and returns 404 for an unknown payment, and verify with integration tests for settle, settle twice and unknown payment

## 2. Publish and consume (about 1.5 h)

- [x] 2.1 Make payments-api publish `PaymentAccepted` after the ledger call, and verify the message has a `traceparent` header and a message waits on the queue when a payment is posted with the worker stopped
- [x] 2.2 Add `settlement-worker` with ServiceDefaults: consume, settle through ledger-api, ack only after success; verify with an integration test that a posted payment becomes settled
- [x] 2.3 Add an integration test that publishes a malformed message, and verify it reaches the dead-letter queue after 5 deliveries

## 3. Docs (about 15 min)

- [x] 3.1 Update the README with the settlement flow, the management UI address, and the known gap (an event is lost if payments-api crashes between the ledger write and the publish), and verify the address opens the UI

## 4. End-to-end check

- [x] 4.1 Post a payment and verify one trace spans payments-api, ledger-api and settlement-worker; publish a malformed message from the management UI and verify it ends up dead-lettered

## Workflow follow-up

- Commit, push and archive the change, then move `add-payment-provider` into `openspec/changes/` and add its `.openspec.yaml`.
