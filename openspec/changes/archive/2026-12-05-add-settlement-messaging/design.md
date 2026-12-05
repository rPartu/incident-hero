# Design: Add settlement messaging

## Context
payments-api and ledger-api talk over HTTP only. See proposal.md for why settlement needs a broker.

## Goals / Non-Goals
- Goals: real redelivery and dead-lettering, and traces that cross the broker.
- Non-Goals: exactly-once delivery, multiple consumers, outbox pattern.

## Decisions
- **RabbitMQ.Client directly, through Aspire's client integration**, so you see acks, redelivery and headers yourself. Alternative: MassTransit or another abstraction. Rejected because it would hide exactly what the poison-message scenario tests.
- **One `settlement` quorum queue, published to through the default exchange.** payments-api publishes with the queue name as the routing key; no custom exchange or bindings. Both services declare the queue at startup (declaring is idempotent), so either can start first. Alternative: a dedicated settlement exchange. Rejected because there is only one consumer, so routing adds nothing.
- **Delivery limit of 5 and a dead-letter exchange.** Quorum queues enforce delivery limits natively, so the poison loop ends predictably. The dead-letter exchange routes to a `settlement-dead-letter` queue. Alternative: a classic queue with retry counting in the worker. Rejected as more code for the same result.
- **The client's built-in tracing.** RabbitMQ.Client 7 creates publish and consume spans and writes `traceparent` into the message headers itself; Aspire's integration turns it on. Alternative: propagate by hand with the OpenTelemetry propagator API. Rejected unless the end-to-end trace check shows a gap, in which case add it in the publisher and consumer only.
- **Publish after the ledger call succeeds**, accepting that a crash between the two loses an event. Alternative: an outbox, which would fix it and is out of scope.

## Under the hood
- **Exchanges, queues, bindings**: publishers send to an exchange; bindings route to queues;
  consumers read queues. The default exchange is built in and routes a message to the queue named
  by its routing key, which is all one queue needs.
- **Acknowledgements**: the worker acks after processing; a reject or crash returns the message for
  redelivery - which is how a poison message loops. This must be `basic.reject`, not `basic.nack`:
  since RabbitMQ 4.3, a same-consumer nack-requeue no longer counts toward the delivery limit, so a
  worker that nacks loops forever instead of ever reaching the dead-letter queue.
- **Dead-letter exchange and delivery limit**: after N failed deliveries RabbitMQ moves the message to
  the dead-letter exchange instead of retrying forever.
- **Trace context across the broker**: HTTP headers don't exist here, so the client writes `traceparent`
  into the message headers on publish and reads it on consume; without that, the trace breaks at the queue.
- **Worker service**: a `BackgroundService` hosted with the same ServiceDefaults, so it exports
  telemetry like the APIs.

## Risks / Trade-offs
- [Lost event if payments-api crashes between ledger write and publish] → accepted for the lab; noted in the README as a known gap.
- [The consume span starts a new trace instead of continuing the publisher's] → the verification task checks one trace spans all three services; if it doesn't, propagate by hand as described under Decisions.
