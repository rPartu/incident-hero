# scenario-harness/commands Specification

## Purpose

The harness's apply, trigger and reset commands: planting a scenario's defect in a throwaway
workspace, setting off its fault in the running lab, and clearing both away afterwards.

## Requirements

### Requirement: Applying a scenario plants its defect in a clean workspace
The harness SHALL apply a scenario by building a new workspace beside the repo from an allowlist
of the repo's paths at the current commit, applying the scenario's defect patch there, and
recording the result as the first commit of a new git repository. The lab SHALL build and start
from the workspace. The main checkout stays unchanged.

#### Scenario: Apply provider-timeouts
- **WHEN** the harness applies the provider-timeouts scenario
- **THEN** a workspace exists whose code contains the defect
- **AND** the lab builds and starts from it
- **AND** the main checkout has no changes

#### Scenario: A workspace already exists
- **WHEN** the harness applies a scenario while a scenario workspace already exists
- **THEN** it stops with a message saying to reset first
- **AND** the existing workspace is unchanged

#### Scenario: Defect patch does not apply
- **WHEN** the scenario's defect patch does not apply cleanly to the current commit
- **THEN** the harness stops with an error naming the scenario
- **AND** no workspace is left behind

### Requirement: Triggering a scenario sets off its fault in the running lab
The harness SHALL fire a scenario's trigger against the lab that is already running, and SHALL
fail with a clear message when the lab is not running.

#### Scenario: Trigger provider-timeouts
- **WHEN** the lab is running from the scenario workspace and the harness triggers
  provider-timeouts
- **THEN** the provider becomes slower than payments-api's time budget

#### Scenario: Lab not running
- **WHEN** the harness triggers a scenario and the lab is not running
- **THEN** it stops with a message saying the lab must be started first

### Requirement: A trigger can seed the lab's database
A scenario's trigger SHALL be able to run SQL against the running lab's ledger database without
the person running it supplying a password, and with no change to any service's code or
configuration.

#### Scenario: Trigger missing-index
- **WHEN** the lab is running from the scenario workspace and the harness triggers missing-index
- **THEN** the ledger holds 1.75 million more entries than before
- **AND** no lab service restarts

#### Scenario: Database not running
- **WHEN** the harness triggers missing-index and the lab's Postgres container is not running
- **THEN** it stops with a message saying the lab must be started first
- **AND** no SQL is run

#### Scenario: SQL fails
- **WHEN** the trigger's SQL fails in the database
- **THEN** the harness stops with an error that includes the database's message

### Requirement: Resetting removes the scenario workspace
The harness SHALL remove the scenario workspace on reset, discarding any change made in it.

#### Scenario: Reset after a scenario
- **WHEN** the harness resets after a scenario was applied and changed
- **THEN** the workspace no longer exists
- **AND** the main checkout is unchanged

### Requirement: Resetting discards the lab's ledger data
The harness SHALL remove the lab's persistent ledger data on reset, so the schema changes and
rows a scenario left behind don't carry over: the next lab start creates the database from
scratch.

#### Scenario: Reset after missing-index
- **WHEN** missing-index was applied and triggered, the lab is stopped, and the harness resets
- **THEN** the lab's ledger data no longer exists
- **AND** the next lab started from the main checkout has the main code's schema and no seeded
  entries

#### Scenario: Lab still running
- **WHEN** the harness resets while a container is still using the lab's ledger data
- **THEN** it stops with a message naming the container and saying to stop the lab first
- **AND** the workspace and the ledger data are unchanged

#### Scenario: No ledger data
- **WHEN** the harness resets and the lab has never stored ledger data
- **THEN** it removes the workspace and succeeds

### Requirement: A trigger can publish a message to the lab's broker
A scenario's trigger SHALL be able to publish a message to a queue on the running lab's RabbitMQ
broker without the person running it supplying a password, and with no change to any service's
code or configuration. It SHALL publish to the dev lab's broker only, never to a broker that a
test run started.

#### Scenario: Trigger poison-message
- **WHEN** the lab is running from the scenario workspace and the harness triggers poison-message
- **THEN** one PaymentAccepted event for a payment ID the ledger doesn't know is on the
  settlement queue
- **AND** no lab service restarts

#### Scenario: Broker not running
- **WHEN** the harness triggers poison-message and the dev lab's RabbitMQ container is not
  running
- **THEN** it stops with a message saying the lab must be started first
- **AND** nothing is published

#### Scenario: Test lab running alongside
- **WHEN** a test run's lab is running and the dev lab is not, and the harness triggers
  poison-message
- **THEN** it stops with a message saying the lab must be started first
- **AND** nothing is published to the test lab's broker

#### Scenario: Message not routed
- **WHEN** the trigger's queue does not exist on the broker
- **THEN** the harness stops with an error saying the message was not routed to any queue
