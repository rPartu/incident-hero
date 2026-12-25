# Runbook: messages on a queue keep failing

Use this when a queue's consumer logs failures, a dead-letter queue starts filling, or a service
called by a consumer gets far more requests than its callers explain. It says how to tell a
message that keeps failing from a consumer that is down or one that is behind, and how to find
the message.

The queries take two parameters:
- `<queue>`: the queue the consumer reads (for example `settlement`). Its dead-letter queue is
  `<queue>-dead-letter`.
- `<service>`: the consumer, as `service_name` in the telemetry (for example `settlement-worker`).

In this lab one queue carries messages: payments-api publishes a `PaymentAccepted` event to
`settlement` for each accepted payment, and settlement-worker settles it by calling ledger-api.
The queue is a quorum queue with a delivery limit of 5 and a dead-letter exchange.

All queries run in Grafana (<http://localhost:3000>), under Explore.

## How a failing message should behave

The consumer acknowledges a message only once it has processed it. When processing fails it hands
the message back to the broker, which delivers it again. Each quorum-queue message carries a
delivery count, and once a message has been delivered more times than the queue's
`x-delivery-limit`, the broker moves it to the dead-letter exchange instead, and so to
`<queue>-dead-letter`. A message that can never succeed should therefore be tried a few times,
within a second or so, and then wait in the dead-letter queue for a human.

Which hand-backs count toward the limit depends on how the consumer returns the message and on
the RabbitMQ version. In RabbitMQ 4.3 and later, `basic.reject` counts a delivery and
`basic.nack` does not, so a consumer that nacks never reaches the limit. Check the version with
`docker exec <rabbitmq container> rabbitmq-diagnostics -q server_version`.

## Symptoms

On the **Incident Hero overview** dashboard. Its panels use 5-minute rates, so they take a few
minutes to settle after a change:
- **Queue depth** of `<queue>-dead-letter` rises: messages are failing and being set aside. Or it
  stays at 0 while the consumer keeps logging failures: messages are failing and *not* being set
  aside.
- **Request rate** of the service the consumer calls rises with no change in its callers' rates:
  the consumer is retrying.
- **Error rate** may stay at 0: the panel counts 5xx responses, and a consumer that is told "not
  found" gets a 4xx.
- **Queue depth** of `<queue>` rises only if the consumer is down or behind (see below).

## Where to look

### Metrics (Prometheus)

Messages waiting in each queue, and messages delivered to a consumer but not yet acknowledged:

```promql
sum by (queue) (rabbitmq_detailed_queue_messages_ready)
```

```promql
sum by (queue) (rabbitmq_detailed_queue_messages_unacked)
```

The consumer's outgoing calls, by the port it calls and the status it gets back. A message that
keeps failing shows as one status code at a rate far above the rate messages are published:

```promql
sum by (server_port, http_response_status_code) (rate(http_client_request_duration_seconds_count{service_name="<service>"}[5m]))
```

The same calls from the receiving service's side, by route and status:

```promql
sum by (service_name, http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count[5m]))
```

### Logs (Loki)

The consumer's failures, split by whether the message was a redelivery. Failures that are almost
all redeliveries are the same few messages coming round again:

```logql
sum by (Redelivered) (count_over_time({service_name="<service>"} |= "Failed to settle" [1m]))
```

Its unreadable messages, logged as errors:

```logql
{service_name="<service>"} | detected_level="error"
```

The consumer's log line names the delivery, not the message's content. To find which message
it is, look at what the receiving service logged for those requests. For ledger-api, settles for
entries it doesn't have, counted by entry:

```logql
sum by (EntryId) (count_over_time({service_name="ledger-api"} |= "Settle requested for unknown entry" [1m]))
```

One ID with thousands of lines a minute is one message being retried. Many IDs with a handful each
are many messages failing once or twice.

### Traces (Tempo)

The consumer's deliveries that ended in an error from the service it called:

```traceql
{resource.service.name="ledger-api" && span.http.response.status_code>=400}
```

A message that payments-api published carries its trace context, so its delivery joins the
payment's trace, under payments-api's `POST /payments`. A message published another way (by hand,
by a script, from another system) has none: each of its deliveries is a trace of its own, rooted
at the consumer's `deliver <queue>` span.

### The broker

The RabbitMQ management UI's queue page shows the same ready and unacked counts, the delivery
limit and the dead-letter exchange in the queue's arguments. A message that is always unacked
can't be inspected with "Get messages" while the consumer holds it; once it is in
`<queue>-dead-letter` it can, and its `x-death` header says why it was dead-lettered.

## Telling it apart from look-alikes

- **One message keeps failing, and is never set aside.** `<queue>` has nothing ready and a
  steady 1 unacked; the dead-letter queue doesn't grow; the consumer's failures run at hundreds a
  second, almost all redeliveries, for one message. Other messages are still processed. Look at
  how the consumer hands failed messages back, and at the queue's delivery limit.
- **Messages fail and are set aside.** The dead-letter queue grows, in steps of whatever failed.
  The consumer's failures come in groups of the delivery limit per message, and then stop for
  that message. The broker is doing its job: find out why those messages fail.
- **The consumer is down.** `<queue>` ready climbs at the publish rate, unacked is 0, and the
  consumer logs nothing. Nothing reaches the service it calls.
- **The consumer is behind.** `<queue>` ready climbs more slowly, or holds steady at a high
  value; the consumer is busy and succeeding. Its calls are slow rather than failing (see the
  slow-dependency and slow-database runbooks).
- **The service the consumer calls is down.** Every message fails, not one, with 5xx or
  connection errors; the dead-letter queue fills with ordinary messages after the delivery limit.
