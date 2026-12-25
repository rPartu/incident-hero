# Spec Delta

## ADDED Requirements

### Requirement: The stubbed provider accepts voids
The stubbed payment provider SHALL answer a void request for an idempotency key with success,
whether or not it authorised a payment for that key, and SHALL be switchable to answer voids with a
server error while the lab runs, without restarting the provider or any service.

#### Scenario: Void a key
- **WHEN** payments-api asks the provider to void the authorisation for a key
- **THEN** the provider answers with success

#### Scenario: Void errors switched on
- **WHEN** a trigger switches the provider's void errors on
- **THEN** each later void request gets a 5xx response
- **AND** no lab service restarts
