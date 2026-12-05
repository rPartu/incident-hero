# Spec Delta

## ADDED Requirements

### Requirement: Traces cross the broker
The trace of a payment SHALL continue through the message broker into the settlement-worker spans.

#### Scenario: End-to-end trace
- **WHEN** a payment is accepted and settled
- **THEN** one trace includes spans from payments-api, ledger-api and settlement-worker
