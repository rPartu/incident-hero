# Spec Delta

## Purpose

Stands in for a third-party payment provider that authorises payments. A scenario can make it slow
or failing while the lab runs. It is lab scaffolding, not a system under test.

## ADDED Requirements

### Requirement: Provider authorises payments
The payment provider SHALL answer every authorisation request with success, without delay,
unless a trigger has changed its behaviour.

#### Scenario: Healthy provider
- **WHEN** payments-api sends an authorisation request to the provider and no trigger is active
- **THEN** the provider responds with success in well under the payments-api time budget

### Requirement: Provider delay can be changed while the lab runs
The provider's response delay SHALL be changeable while the lab is running, without restarting
the provider or any other service.

#### Scenario: Delay added
- **WHEN** a trigger sets the provider's delay to 10 seconds
- **THEN** each later authorisation response takes at least 10 seconds
- **AND** no lab service restarts

### Requirement: Provider errors can be changed while the lab runs
The provider SHALL be switchable, while the lab runs, to answer authorisation requests with a
server error.

#### Scenario: Errors switched on
- **WHEN** a trigger switches the provider's errors on
- **THEN** each later authorisation request gets a 5xx response

### Requirement: Provider starts healthy
The provider SHALL start with no delay and no errors every time the lab starts, so a trigger from
an earlier run never carries over.

#### Scenario: Restart after a trigger
- **WHEN** a trigger has slowed the provider and the lab is stopped and started again
- **THEN** the provider answers authorisation requests with success and no added delay

### Requirement: Provider sends no telemetry
The provider SHALL export no logs, metrics or traces, like a real third party. What the lab knows
about the provider comes from payments-api's side of the calls.

#### Scenario: Querying the provider's telemetry
- **WHEN** payments have been authorised and Loki is queried for `{service_name="payment-provider"}`
- **THEN** no log lines are returned
- **AND** payments-api's traces contain a client span for each call to the provider
