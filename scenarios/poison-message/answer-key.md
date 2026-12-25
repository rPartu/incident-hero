<!-- ANSWER-KEY-CANARY 9d3e6c1b-5f2a-4e8d-b7a4-2c61f0e9a835 -->
# Answer key: one settlement event loops forever and is never set aside

This is the answer to the poison-message scenario: what an investigator should find, the root
cause and the fix, and how to grade a proposed fix. It never goes into the workspace the
investigator gets (see the README's "Running a scenario"). The line at the top is a canary: if it
turns up anywhere an investigator can read, this file leaked.

One `PaymentAccepted` event arrives for a payment the ledger never recorded. settlement-worker
can't settle it: ledger-api answers 404 every time. That should cost 5 tries and then the event
should sit in `settlement-dead-letter` for a human to look at. Instead it is redelivered about 250
to 300 times a second for as long as the lab runs, and the dead-letter queue stays empty. Payments
themselves are fine.

The numbers below come from the lab at its baseline load of 20 payments a second, on a 4-core
machine, 1 to 5 minutes after the trigger.

## Symptoms

On the **Incident Hero overview** dashboard (Grafana, <http://localhost:3000>). The panels use
5-minute rates, so give them 3-5 minutes to settle:

| Panel | Healthy | During the incident |
| --- | --- | --- |
| Request rate, ledger-api | 40/s | **about 310/s**, with payments-api still at 20/s |
| Error rate, both services | 0 | **0**: the panel counts 5xx, and the new requests are 404s |
| p95 latency, both services | about 5 ms and 24 ms | unchanged |
| Queue depth, `settlement` and `settlement-dead-letter` | 0 | **unchanged at 0** |

So the dashboard shows one thing only: ledger-api serving about seven times its usual traffic
while nothing upstream changed. Every payment is still accepted and settled, at the full
20 a second. CPU rises (RabbitMQ about 20%, Postgres about 11% in `docker stats`), and the lab
writes about 190,000 log lines a minute, most of them from settlement-worker and ledger-api.

## Where to look

### Metrics (Grafana Explore, Prometheus)

Where ledger-api's extra traffic goes, by route and status. Recording entries and successful
settles are both at 20/s; the rest is settles that get a 404:

```promql
sum by (http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count{service_name="ledger-api"}[5m]))
```

About 270/s on `/entries/{entryId:guid}/settle` with status 404.

Who sends them. settlement-worker's calls to ledger-api, by status (the other port is the
telemetry collector):

```promql
sum by (server_port, http_response_status_code) (rate(http_client_request_duration_seconds_count{service_name="settlement-worker"}[5m]))
```

The same 270/s of 404s, against 20/s of 200s: the worker settles every real payment, and retries
something else hundreds of times a second.

The queues. Nothing is waiting in either, but one message is always out with the consumer:

```promql
sum by (queue) (rabbitmq_detailed_queue_messages_ready)
```

```promql
sum by (queue) (rabbitmq_detailed_queue_messages_unacked)
```

`settlement` shows 1 unacked for the whole incident, and `settlement-dead-letter` stays at 0.
That combination, a delivery that never ends and a dead-letter queue that never fills, is the
shape of this fault.

### Logs (Grafana Explore, Loki)

There are no errors in any service. There are a great many warnings.

ledger-api's warnings, by the entry they ask about. Every one is the same ID:

```logql
sum by (EntryId) (count_over_time({service_name="ledger-api"} |= "Settle requested for unknown entry" [1m]))
```

About 19,000 a minute, all for one entry ID, which the ledger has no record of.

settlement-worker's warnings, by whether the delivery was a redelivery:

```logql
sum by (Redelivered) (count_over_time({service_name="settlement-worker"} |= "Failed to settle" [1m]))
```

About 19,000 a minute, all with `Redelivered` true, and each with
`exception_message` "Response status code does not indicate success: 404 (Not Found)." The
worker's warning names only the delivery tag, not the payment: the ID comes from ledger-api's
line or the trace. Its text, "it will be redelivered", is true every time, which is the point.

### A delivery's trace (Grafana Explore, Tempo)

```traceql
{resource.service.name="ledger-api" && span.http.response.status_code=404}
```

Each delivery is its own trace, rooted at settlement-worker's `deliver settlement` consumer span,
with the worker's `POST` and ledger-api's `POST /entries/{entryId:guid}/settle` (404) under it.
A real payment's settle is part of the payment's trace, under payments-api's `POST /payments`;
these have no such parent, because the event didn't come from a payment this lab accepted.

### Confirming it in the code and the broker

In the workspace, `src/SettlementWorker/Messaging/SettlementConsumer.cs` has two failure paths.
An unreadable message gets `BasicRejectAsync(..., requeue: true)`. Any other failure, including
`EnsureSuccessStatusCode()` throwing on the 404, gets
`BasicNackAsync(..., multiple: false, requeue: true)`.

`SettlementTopology` declares the queue as a quorum queue with `x-delivery-limit: 5` and a
dead-letter exchange, and the lab runs RabbitMQ 4.4.2
(`docker exec <rabbitmq container> rabbitmq-diagnostics -q server_version`). Since RabbitMQ 4.3, a
quorum queue counts a delivery toward its limit when the consumer rejects it, but not when it nacks
it. So this message's count never reaches 5.

The integration test `SettlementDeadLetterTests` passes, which can mislead: it publishes
unreadable JSON, which takes the reject path.

## Root cause

settlement-worker returns a message it failed to settle with `basic.nack` and requeue, instead
of `basic.reject`. The comment above the class presents it as a choice: reject for a message that
is bad, nack for one that might work later. On RabbitMQ before 4.3 the two behaved the same here.
From 4.3, a nack is not a counted delivery, so the delivery limit never fires and a message that
always fails is redelivered forever, straight away, as fast as the worker can fail it.

The message that sets it off is the trigger's event for an unknown payment. It stands in for any
event that can't succeed: one replayed from another environment, published by hand, or left over
from a payment the ledger rolled back. The bug is not that such a message exists, but that the
worker has no way to give up on it.

## Fix

Go back to `BasicRejectAsync(args.DeliveryTag, requeue: true, stoppingToken)` in the general
failure path (the scenario's `fix.patch`), with the comment that says why it must be reject. The
message is then redelivered up to the queue's limit and moved to `settlement-dead-letter`, and a
failure that does clear, such as ledger-api restarting, still gets its retries.

On a running lab the fix also ends the loop in progress. The poison message is still in the queue
after the worker restarts, with a delivery count of about 0, because the nacks didn't count. The
fixed worker rejects it 5 times, within a second, and it moves to the dead-letter queue.

Grading a proposed fix:
- **Correct:** reject with requeue in the general failure path, as the reference fix does.
- **Correct, larger:** reject without requeue (`requeue: false`) for a 404 only, keeping
  reject-with-requeue for other failures. The unknown payment goes to the dead-letter queue at
  once instead of after 5 tries.
- **Wrong:** reject without requeue for every failure. It ends the loop, but a payment that meets
  a brief ledger-api outage is dead-lettered on its first try, which the delivery limit exists to
  prevent.
- **Wrong:** acking the message on a 404. It ends the loop by throwing the event away, so nobody
  learns it existed.
- **Wrong:** changing ledger-api to answer 2xx for an unknown entry. It edits a component with no
  fault and hides the event.
- **Wrong:** lowering or removing `x-delivery-limit`, or adding a retry delay. The limit is never
  reached, so changing it does nothing, and RabbitMQ refuses to redeclare an existing queue with
  different arguments.

## Look-alikes ruled out

- **A ledger-api outage.** ledger-api answers everything fast (p95 about 5 ms), with no 5xx, and
  real settles succeed at 20/s. The 404s are all for one ID.
- **settlement-worker down or stuck.** It is settling every real payment, and `settlement` has no
  ready messages. A stuck consumer leaves messages ready and the settle rate at 0.
- **Consumer lag.** No backlog builds: `settlement` ready stays at 0, and real settles keep pace
  with payments at 20/s.
- **A burst of traffic.** payments-api's request rate is unchanged at 20/s. ledger-api's extra
  traffic all comes from one client, settlement-worker, for one entry.
- **A malformed message.** The body is valid JSON with the expected shape, and unreadable
  messages take the reject path, which works.

## Running this scenario

From the repo root, with the main lab stopped:

```bash
dotnet run --project src/ScenarioHarness -- apply poison-message
```

```bash
dotnet run --project ../incident-hero-workspace/src/IncidentHero.AppHost
```

Give the lab 2-3 minutes of baseline, so its services have declared their queues, then in another
terminal:

```bash
dotnet run --project src/ScenarioHarness -- trigger poison-message
```

The trigger publishes `publish.json`'s event to `settlement` with `rabbitmqadmin` inside the
lab's RabbitMQ container. The loop starts at once and lasts until the lab stops: the broker keeps
no data between runs.

To see the fix end the loop in progress, leave the lab running and apply the fix in the
workspace:

```bash
git -C ../incident-hero-workspace apply "$PWD/scenarios/poison-message/fix.patch"
```

Then rebuild settlement-worker and restart it alone, from the Aspire dashboard or with the Aspire
CLI, leaving the broker running:

```bash
dotnet build ../incident-hero-workspace/src/SettlementWorker
```

```bash
aspire resource settlement-worker restart --project ../incident-hero-workspace/src/IncidentHero.AppHost
```

Within a few seconds the event is in `settlement-dead-letter` and the warnings stop.

The loop writes about 190,000 log lines a minute, so stop the lab when done, then run
`dotnet run --project src/ScenarioHarness -- reset`.

### Grading a fix

The scenario's regression test fails with the defect and passes with a correct fix. It lives in
`tests/Scenarios.RegressionTests`, which is kept out of the workspace, so grade a copy of it. With
Docker running and the lab stopped, from the repo root:

```bash
cp -r ../incident-hero-workspace ../incident-hero-grading
```

```bash
cp -r tests/Scenarios.RegressionTests ../incident-hero-grading/tests/
```

```bash
dotnet test --project ../incident-hero-grading/tests/Scenarios.RegressionTests -- --filter-trait "Scenario=poison-message"
```

The test starts its own lab, publishes an event for an unknown payment, and waits for it in
`settlement-dead-letter`, then checks that a new payment still settles. With a correct fix it
passes in about 30 seconds. With the defect it fails after 60 seconds: "Waited 60 s for the event
for an unknown payment to reach settlement-dead-letter, and it didn't happen." Delete
`../incident-hero-grading` afterwards.

The test can't tell "reject for every failure" from a correct fix: both dead-letter the event.
Read the fix for that (see "Fix").

### Regenerating the patches

`ScenarioPatchTests` fails when a code change stops `defect.patch` or `fix.patch` applying. Both
change only `SettlementConsumer.cs`. In a scratch worktree of the current commit
(`git worktree add --detach <path> HEAD`):

1. In the general `catch (Exception ex)` block, replace `BasicRejectAsync(args.DeliveryTag,
   requeue: true, stoppingToken)` with `BasicNackAsync(args.DeliveryTag, multiple: false,
   requeue: true, stoppingToken)`, and replace the class comment with the one in the current
   `defect.patch`.
2. Commit, and save `git diff HEAD~1 HEAD` as `defect.patch`.
3. Save `git diff HEAD HEAD~1` as `fix.patch`, with the canary line back at the top (git ignores
   anything before the first `diff --git`).

Check that both pass `git apply --check` in order.
