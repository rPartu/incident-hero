# Spec Delta

## ADDED Requirements

### Requirement: Entries can be marked settled
ledger-api SHALL let a client mark the entry for a payment ID as settled, and report each entry's
settlement status. Marking an already settled entry SHALL succeed without changing it.

#### Scenario: Settle an entry
- **WHEN** a client marks the entry for payment `pay-1` as settled
- **THEN** the entry for `pay-1` is reported as settled

#### Scenario: Settle twice
- **WHEN** a client marks the entry for payment `pay-1` as settled a second time
- **THEN** ledger-api responds with success and the entry stays settled

#### Scenario: Unknown payment
- **WHEN** a client marks a payment ID with no ledger entry as settled
- **THEN** ledger-api responds 404
