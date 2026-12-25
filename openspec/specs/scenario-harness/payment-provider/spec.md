# scenario-harness/payment-provider Specification

## Purpose

The stubbed payment provider that scenarios act on: a stand-in for a third party whose behaviour a
trigger can change while the lab runs.

## Requirements

### Requirement: The stubbed provider can be slowed or failed while the lab runs
The stubbed payment provider's response delay SHALL be changeable, and it SHALL be switchable to
answer with a server error, while the lab runs, without restarting the provider or any service.

#### Scenario: Delay added
- **WHEN** a trigger sets the provider's delay to 10 seconds
- **THEN** each later authorisation response takes at least 10 seconds
- **AND** no lab service restarts

#### Scenario: Errors switched on
- **WHEN** a trigger switches the provider's errors on
- **THEN** each later authorisation request gets a 5xx response
- **AND** no lab service restarts

### Requirement: The stubbed provider starts healthy
The stubbed provider SHALL start with no delay and no errors every time the lab starts, so a
trigger from an earlier run never carries over.

#### Scenario: Restart after a trigger
- **WHEN** a trigger has slowed the provider and the lab is stopped and started again
- **THEN** the provider answers authorisation requests with success and no added delay

### Requirement: The stubbed provider sends no telemetry
The stubbed provider SHALL export no logs, metrics or traces, like a real third party, so what the
lab knows about it comes only from its callers.

#### Scenario: Querying the provider's telemetry
- **WHEN** payments have been authorised and Loki is queried for `{service_name="payment-provider"}`
- **THEN** no log lines are returned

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
