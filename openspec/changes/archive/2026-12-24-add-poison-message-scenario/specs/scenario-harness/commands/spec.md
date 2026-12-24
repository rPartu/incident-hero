# Spec Delta

## ADDED Requirements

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
