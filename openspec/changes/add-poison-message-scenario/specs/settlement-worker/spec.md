# Spec Delta

## MODIFIED Requirements

### Requirement: Undeliverable messages are dead-lettered
Messages that fail processing more than the delivery limit SHALL move to the dead-letter queue.

#### Scenario: Malformed message
- **WHEN** a malformed message is published to the settlement queue
- **THEN** after the delivery limit it is in the dead-letter queue and no longer redelivered

#### Scenario: Payment unknown to the ledger
- **WHEN** a well-formed PaymentAccepted event is published for a payment ID the ledger has no
  entry for
- **THEN** after the delivery limit it is in the dead-letter queue and no longer redelivered
- **AND** settlement-worker went on settling other payments meanwhile
