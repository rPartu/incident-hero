# Design

## Context
- settlement-worker's `SettlementConsumer` reads `PaymentAccepted` events from the `settlement`
  quorum queue with manual acks and calls ledger-api's `POST /entries/{id}/settle`. It acks on
  success. It has two failure paths, and both call `BasicRejectAsync(requeue: true)`: one for
  bodies that aren't valid JSON (`JsonException`, logged as an error) and one for everything
  else (logged as a warning with `Redelivered`).
- Both services declare the queue with `x-delivery-limit: 5` and a dead-letter exchange that
  routes to `settlement-dead-letter`. RabbitMQ, not the worker, counts deliveries and
  dead-letters a message.
- ledger-api answers 404 for a settle on an unknown entry, and logs a warning for each one
  ("Settle requested for unknown entry {EntryId}"). The worker's `LedgerClient` calls
  `EnsureSuccessStatusCode()`, so a 404 throws `HttpRequestException` into the general failure
  path. The standard resilience handler from ServiceDefaults does not retry a 404, so each
  delivery makes one HTTP call.
- The AppHost uses `AddRabbitMQ("rabbitmq").WithManagementPlugin()` with no tag, which gives
  `rabbitmq:4.4-management` today (4.4.2). Aspire generates the password and gives the container
  `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS`. The container has no data volume, so each
  lab start gets a fresh broker. Aspire proxies container endpoints: the port it shows is its
  own proxy's, and the container's published host port is random.
- `IncidentHero.IntegrationTests` has `SettlementDeadLetterTests`, which publishes
  `not valid json` and waits for it in `settlement-dead-letter`. Regression tests compile the
  integration tests' `Support/` folder (`Eventually`, `AppHostFixture`) and already reference
  `RabbitMQ.Client`.
- The harness has `WireMockTrigger` (HTTP to a fixed port) and `PostgresTrigger` (`docker exec`
  into the container found by its named volume, with the password read inside the container).
  `Docker.Run` and `ExternalCommand` run docker with optional standard input.

## Goals / Non-Goals

**Goals:**
- A defect that is one believable line, in the component that owns the behaviour, and that the
  existing tests on `main` don't catch.
- A trigger that publishes one message to the dev lab's broker using only Docker, with the
  password staying inside the container.
- A regression test that is deterministic: it waits for an outcome, with a timeout far above
  the time the fix needs.

**Non-Goals:**
- A general broker tool in the harness. The trigger publishes one message to one queue.
- Changing how many times a message is tried, or adding a retry delay. The delivery limit of 5
  stays as it is.
- Surviving the poison message across a lab restart. The broker has no volume, so a restart
  clears it; that is how the dev lab works today, and it keeps `reset` unchanged.

## Decisions

### 1. The defect nacks in the general failure path only
`defect.patch` changes the general `catch (Exception ex)` block from
`BasicRejectAsync(args.DeliveryTag, requeue: true, ...)` to
`BasicNackAsync(args.DeliveryTag, multiple: false, requeue: true, ...)`. It also rewords the
class comment: the sentence that says this must be `basic.reject` goes, and the comment says
that unreadable messages are rejected and other failures are nacked for a retry.

The story is a developer who read the AMQP methods as meaning different things: reject says
"this message is bad", nack says "I couldn't process it right now". A ledger call failing looks
like the second case, so they switched it to nack. On RabbitMQ before 4.3 that worked the same.
On 4.3 and later a nack is not counted as a delivery, so a message that fails every time is
never dead-lettered.

The `JsonException` path keeps reject. That is what keeps `SettlementDeadLetterTests` passing
with the defect, so the agent's workspace shows a green test suite, as a real incident would
after a change that passed CI. It also makes the defect hide behind a test that looks like it
covers dead-lettering.

- *Alternative, nack in both paths:* rejected. The existing dead-letter test would fail in the
  workspace, which hands the agent the answer, and a real change like that would not have
  passed CI.
- *Alternative, removing `x-delivery-limit` from the queue declaration:* rejected. RabbitMQ
  refuses to redeclare a queue with different arguments (`PRECONDITION_FAILED`), so it would
  only show on a fresh broker, and payments-api declares the queue too, so the patch would touch
  two services. It is also a config fault more than a code one, which is the bad-config-rollout
  scenario's ground.
- *Alternative, ledger-api failing a second settle of a settled entry:* rejected. It needs a
  duplicate event that the lab never produces on its own, so the trigger would have to look up a
  settled payment first, and the existing "settle twice" integration test would fail with it.

### 2. The reference fix goes back to reject
`fix.patch` restores `BasicRejectAsync(args.DeliveryTag, requeue: true, ...)` and the comment
that explains why it must be reject. That is the smallest correct fix, and it keeps retries for
failures that may pass, such as ledger-api being briefly down.

On a running lab the poison message is still in the queue after the fix. Its delivery count is
still 0 or 1, because nacks didn't count, so the fixed worker gets it at most 5 more times and
then RabbitMQ dead-letters it.

The answer key grades two other fixes:
- *Rejecting with `requeue: false` for a 404 only:* correct and acceptable. It dead-letters the
  message at once instead of after 5 tries. It is a larger change than the reference fix.
- *Rejecting with `requeue: false` for every failure:* incorrect. It dead-letters every payment
  that meets a brief ledger outage, which the delivery limit exists to avoid.
- *Changing ledger-api to answer 2xx for an unknown entry:* incorrect. It hides the poison
  message instead of dead-lettering it, edits a component that has no fault, and breaks the
  ledger-api spec's "Unknown payment" scenario.

### 3. The trigger publishes with `rabbitmqadmin` inside the RabbitMQ container
A new `RabbitMqTrigger : ITrigger` with `FileName => "publish.json"`. The file is:

```json
{ "routingKey": "settlement", "payload": { "PaymentId": "<fixed GUID>" } }
```

The trigger reads it with `System.Text.Json`, finds the dev lab's RabbitMQ container (decision
4), and runs:

```
docker exec -i <container> sh -c 'RABBITMQADMIN_USERNAME="$RABBITMQ_DEFAULT_USER" \
  RABBITMQADMIN_PASSWORD="$RABBITMQ_DEFAULT_PASS" exec rabbitmqadmin --non-interactive \
  publish message --routing-key "$1" --payload-file -' sh settlement
```

with the payload's raw JSON on standard input. The shell inside the container expands the
variables, so the password never reaches the harness, its arguments or its output. The routing
key goes in as `$1` rather than pasted into the script. `rabbitmqadmin` v2 (2.35.0 in
`rabbitmq:4.4.2-management`, checked in the image's build history; its `publish message`,
`--payload-file -` and `RABBITMQADMIN_USERNAME`/`PASSWORD` were checked against that binary's
`--help`) calls the management HTTP API on localhost inside the container, the same
`POST /api/exchanges/%2F/amq.default/publish` the earlier plan expected.

The API answers `{"routed": false}` when no queue matched. The trigger turns that into an error,
so a typo in the routing key, or a lab whose services haven't declared the queue yet, fails
loudly instead of saying "published". How `rabbitmqadmin` prints that answer is checked in the
first task; if it doesn't expose it, the trigger checks the queue's message count before and
after instead.

The fixed `PaymentId` is a random GUID chosen once and written into `publish.json`. No ledger
entry can have it, because ledger-api generates entry IDs itself.

- *Alternative, calling the management API from the harness on the host:* rejected. The harness
  would need the generated password (from `docker inspect` or Aspire's user secrets) and a fixed,
  unproxied management port. The Postgres trigger already chose to keep the password inside the
  container, and this keeps the two triggers alike.
- *Alternative, publishing over AMQP with `RabbitMQ.Client` from the harness:* rejected for the
  same password and port reasons, and it adds a package to the harness.
- *Alternative, a `publish.json` that is the message body alone, with the queue fixed in code:*
  rejected. Naming the queue in the file keeps the trigger reusable for the consumer-lag
  scenario, which will publish to the same broker, at the cost of three lines of JSON parsing.

### 4. The dev lab's RabbitMQ container carries a label the trigger filters on
Outside the Testing environment, the AppHost adds
`.WithContainerRuntimeArgs("--label", "incident-hero.lab=dev")` to RabbitMQ. The trigger finds
its container with `docker ps --filter label=incident-hero.lab=dev`, and errors when it finds
none or more than one, with the same messages as the Postgres trigger. `LabSettings` gains the
label, so harness tests can pass a label no container has.

The label lives in the AppHost and `LabSettings` both; a harness test checks they match, as one
already does for the ledger volume.

- *Alternative, a fixed management port:* the proposal's first idea, rejected here. Aspire
  proxies the port, so `docker ps --filter publish=<port>` never matches the container, and
  turning the proxy off for one endpoint is more Aspire than the lab needs. A fixed port would
  also only matter if the harness called the API from the host, which decision 3 rules out.
- *Alternative, a named data volume, found like the Postgres container:* rejected. It would make
  the broker keep messages across restarts, which changes the lab's behaviour, and `reset` would
  have to remove a second volume.
- *Alternative, the image name alone:* rejected. A test run's broker uses the same image, and the
  spec says the trigger never publishes to it.

The label goes on the RabbitMQ container only, not on Postgres: the Postgres trigger already has
a way to find its container, and changing it is not this change's job.

### 5. The RabbitMQ image is pinned to 4.4.2
`AddRabbitMQ("rabbitmq").WithImageTag("4.4.2").WithManagementPlugin()`. `WithManagementPlugin`
turns a version tag into `4.4.2-management`. The scenario depends on two things the image
decides: nacks not counting toward the delivery limit (4.3 and later) and `rabbitmqadmin` being
in the image. Pinning makes an image change a deliberate edit, and CI's dead-letter integration
test and this scenario's regression test check it. Dependabot does not update Aspire container
tags, so the pin is bumped by hand, like the provider's `2.36.0` and Grafana's `0.42.0`.

### 6. The regression test waits for the unknown payment's event in the dead-letter queue
`tests/Scenarios.RegressionTests/PoisonMessageTests.cs`, `[Trait("Scenario", "poison-message")]`,
with its own `AppHostFixture` like the other two. It:

1. waits for the services to declare both queues (as `SettlementDeadLetterTests` does);
2. publishes `{"PaymentId":"<new GUID>"}` to `settlement` over AMQP;
3. waits with `Eventually` (60 s default) for that body in `settlement-dead-letter`;
4. makes one payment through payments-api and waits for it to be reported settled, which covers
   the spec's "went on settling other payments" line.

With the fix, step 3 takes 5 deliveries, well under a second. With the defect the message never
arrives and `Eventually` fails naming what it waited for. The test does not count deliveries
or time anything.

It is not a copy of `SettlementDeadLetterTests` with a different body, and it should not be:
that test covers the unreadable-message path, this one the settlement-failure path. Sharing the
queue-exists helper is left as it is (each test project has its own copy) to avoid touching an
existing test beyond its comment.

### 7. Runbook
`runbooks/failing-messages.md`, written like `slow-dependency.md` and `slow-database.md`:
symptoms of a message consumer in trouble (queue depth, dead-letter depth, the same message ID in
many log lines, `Redelivered` true), where each shows in Grafana and the RabbitMQ management UI,
how to tell "one message keeps failing" from "the consumer is down" and "the consumer is behind",
and what the delivery limit and dead-letter queue are for. It mentions that the RabbitMQ version
changes what counts as a delivery, because an on-call engineer needs to know that, but it names
no scenario, no file and no fix.

## Under the hood
- **Ack, nack and reject.** With manual acks RabbitMQ holds a delivered message until the
  consumer settles it. `basic.ack` removes it. `basic.reject` and `basic.nack` both return it
  (with `requeue: true`) or drop it to the dead-letter exchange (`requeue: false`). Nack is
  RabbitMQ's extension that can settle many deliveries at once (`multiple`); reject is the
  AMQP 0-9-1 original, one delivery at a time.
- **Quorum queues count deliveries.** Each message in a quorum queue carries a delivery count.
  When it passes `x-delivery-limit`, the queue sends the message to its dead-letter exchange
  instead of redelivering it. Since 4.3 the count goes up for a reject but not for a nack, on the
  view that a nack means "not now" rather than "this failed". The consumer is never told the
  count unless it reads the `x-delivery-count` header.
- **Returned messages come back at once.** A requeued message goes to the quorum queue's returns
  and is redelivered as soon as a consumer has capacity. There is no delay, so a message that always
  fails loops as fast as the consumer can fail it: here, one ledger round trip.
- **Dead-letter exchange.** A plain exchange that the queue publishes rejected or over-limit
  messages to, with headers saying why (`x-death`, `x-first-death-reason`). Ours is a fanout
  bound to `settlement-dead-letter`.
- **The management API's publish.** `POST /api/exchanges/{vhost}/{exchange}/publish` takes the
  body and routing key as JSON and publishes over the broker's own AMQP machinery. The default
  exchange is `amq.default` in the URL. The answer says whether any queue received it. It is
  meant for testing, which is all the trigger does.
- **`docker exec` and the container's environment.** `docker exec` starts a process inside a
  running container with the container's environment, so `sh -c` there sees the variables Aspire
  set at creation. `-i` keeps standard input open, which is how the payload gets in.
- **Aspire's proxied endpoints.** For each endpoint Aspire's orchestrator (DCP) listens on the
  host port it shows and forwards to the container's port, which Docker publishes on a random
  host port. That lets Aspire restart a container without the address changing, and it is why a
  Docker port filter can't find the container.

## Risks / Trade-offs
- [The loop floods the logs: two warnings and a trace per delivery, many times a second] → The
  lab is local and the flood is the evidence. The answer key tells the reader to stop the lab
  after the check. The verification task measures the rate and the answer key records it.
- [Other payments slow down behind the loop] → Measured in the verification task, not promised. The
  worker processes one message at a time, and the requeued message keeps coming back between them,
  so settlement may slow down. Either way it is part of the evidence, and the regression test only
  checks that a payment still settles within 60 s with the fix.
- [`rabbitmqadmin` may not print `routed: false` clearly] → First task checks it; the fallback
  is a queue message count before and after.
- [An upgrade to RabbitMQ 4.5+ may change nack again] → The pin makes upgrades deliberate, and
  both the integration test and the regression test run on them.
- [The defect's comment change makes the bug easy to spot by reading the consumer] → Accepted.
  Phase 0 scenarios are the learning set; variants v2–v4 can hide it better.
- [A test lab started from the workspace has no label, so the trigger can't reach it] →
  Intended: the spec says the trigger acts on the dev lab only.

## Migration Plan
None for running systems. After this change, the dev lab's RabbitMQ image is `4.4.2-management`
instead of the floating `4.4-management`, which today is the same image. Rollback is reverting
the change.

## Open Questions
- How `rabbitmqadmin publish message` reports an unrouted message (decision 3). Settled in the
  first task without changing the approach.
