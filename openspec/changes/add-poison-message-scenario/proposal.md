# Add the poison-message scenario

## Why
The harness has two scenarios, and both are latency faults that come in over HTTP: a slow
provider and a slow query. Neither touches the lab's message flow, so an agent can score well
without ever looking at the broker. The third Phase 0 scenario puts the fault in settlement, the
asynchronous path, where the evidence is different again: redelivery counts, queue depths and a
worker's logs instead of request latency. A poison message is the classic case. One message
that can never succeed should fail a few times and be set aside in the dead-letter queue. With
this defect it is never set aside, and it keeps failing for as long as the lab runs.

It is also a real bug that is easy to write today. Since RabbitMQ 4.3, a message returned with
`basic.nack` and requeue no longer counts toward a quorum queue's delivery limit; only
`basic.reject` does. Code that nacks, which is what most examples show, worked on 4.2 and loops
forever on 4.3 and later. The lab runs RabbitMQ 4.4.

## What Changes
- **The poison-message scenario**, in `scenarios/poison-message/`:
  - **Defect patch:** in settlement-worker's consumer, the catch block for settlement failures
    returns the message with `BasicNackAsync(..., requeue: true)` instead of
    `BasicRejectAsync(..., requeue: true)`, and the comments that warn about the difference are
    reworded to match, as a developer making that change would. The separate path for unreadable
    JSON keeps `BasicRejectAsync`, so a malformed message is still dead-lettered and the existing
    dead-letter integration test still passes. Only a message that is well formed but can't be
    settled loops.
  - **Trigger:** publishes one well-formed `PaymentAccepted` event to the `settlement` queue for
    a payment ID the ledger has never recorded, as when an event is replayed from another
    environment or published by hand. Every settle gets a 404 from ledger-api, the worker nacks,
    RabbitMQ redelivers it at once, and the delivery limit never fires: `settlement-dead-letter`
    stays empty while ledger-api logs a 404 and settlement-worker logs a warning on every
    redelivery, many times a second. Other payments still settle around it; how much the loop
    slows them is measured in the design, not promised here.
  - **Reference fix:** reject instead of nack, with the comment restored, so the message is
    dead-lettered after the queue's 5 deliveries. On a running lab the fix also drains the loop:
    the poison message is still in the queue, and once the fixed worker starts rejecting it, it
    reaches the dead-letter queue within 5 deliveries.
  - **Regression test:** publishes a well-formed event for an unknown payment and checks that it
    reaches `settlement-dead-letter`. It fails with the defect (the message never arrives) and
    passes with the fix. It lives in `tests/Scenarios.RegressionTests`, tagged with the scenario
    name like the other two.
  - **Answer key:** root cause, the telemetry that proves it, the fix, and how to grade. The
    misleading evidence is ledger-api's stream of 404s, which points at the ledger; the root cause
    is in settlement-worker. It also says how to grade a fix that dead-letters unsettleable
    messages straight away (`requeue: false`) instead of after 5 tries.
- **A new trigger kind in the harness:** a `RabbitMqTrigger : ITrigger` for a `publish.json`
  file, which names the queue and holds the message body. It publishes through RabbitMQ's
  management HTTP API, as the earlier plan expected, but the call runs inside the lab's RabbitMQ
  container, with `docker exec` and the `rabbitmqadmin` command the `rabbitmq:4.4-management`
  image ships (rabbitmqadmin v2, checked in the image's build history). It authenticates with the
  `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS` that Aspire gives the container, so the
  harness never handles the generated password, the same choice the Postgres trigger made.
  Calling the API from the host instead would need the management port fixed and the password
  read out of Aspire.
- **The dev lab's RabbitMQ gets a fixed management port**, outside the Testing environment like
  the ledger volume, so the trigger can tell the dev lab's container apart from test labs' and a
  human gets a stable management UI address. The design checks this against the alternatives
  (an Aspire container label, or the image name alone).
- **A general runbook for failing messages**, in `runbooks/`, written like the other two: how to
  read queue depth, redeliveries and the dead-letter queue in Grafana and RabbitMQ, and how to
  tell a message that fails from a consumer that is down or behind. It names no scenario and no
  fix.

## Capabilities

### New Capabilities
- None.

### Modified Capabilities
- `settlement`: a well-formed message that fails to settle every time, such as one for a payment
  the ledger doesn't know, is dead-lettered after the delivery limit, not only a malformed one.
  This is the behaviour the regression test protects.
- `scenario-harness`: a trigger can publish a message to the lab's broker, and the dev lab's
  broker has a fixed management port. The spec is already past 10 requirements; it is split in
  the planned spec-renaming change, not here.

## Impact
- New `scenarios/poison-message/` folder: `defect.patch`, `fix.patch`, `answer-key.md`,
  `publish.json`.
- `src/ScenarioHarness`: one new trigger class and its registration, reusing the `Docker` helper
  the Postgres trigger added.
- `src/IncidentHero.AppHost`: the fixed management port for the dev lab only.
- `tests/Scenarios.RegressionTests`: the poison-message test. `tests/ScenarioHarness.Tests`: the
  patch-applies and leak checks pick up the new scenario on their own; the new trigger gets unit
  tests. The comment in `SettlementDeadLetterTests` that says the worker "nacks" is corrected to
  "rejects".
- `runbooks/`: one new runbook. README: the poison-message row describes the symptom as a message
  that keeps failing, not one that fills the dead-letter queue, and the management UI's address.
- No change to the lab's code on `main` beyond the AppHost port. No new packages.
- The scenario depends on RabbitMQ 4.3 or later. Aspire's RabbitMQ integration defaults to the
  floating `4.4` tag (4.4.2 today), so the regression test would pass with the defect if the image
  ever went back to 4.2 or earlier; the design says whether to pin the tag in the AppHost, as the
  provider image is pinned.

## Check
1. Run `apply poison-message`, start the lab from the workspace, and wait for steady load.
2. Run `trigger poison-message`. In Grafana, `settlement-dead-letter` stays at 0 while
   settlement-worker's warnings and ledger-api's 404s for one payment ID climb by many a second,
   and keep climbing past the 5 deliveries the queue allows.
3. Apply the reference fix in the workspace and restart settlement-worker only, leaving the
   broker running. Within seconds the message is in `settlement-dead-letter` and the warnings
   stop.
4. Run `reset`. The workspace is gone and the normal lab starts clean.

## Headline
Makes the accuracy number mean more: a third fault, of a third category (message handling), in
the asynchronous path, with evidence from the broker and the worker's logs rather than request
latency. It also has a planted red herring, ledger-api's 404s, so an agent that blames the
service with the most errors gets scored wrong.

## Out of scope
- Tagging `phase-0` and the Phase 0 write-up.
- Variants v2–v4 of this scenario, and the learning/held-out split.
- Recording telemetry snapshots for replay.
- New RabbitMQ telemetry such as redelivery-rate metrics; the evidence uses the queue metrics
  the collector already scrapes, plus logs and traces.
- The consumer-lag scenario, which also lives in settlement (Phase 2).
- Changing how payments-api publishes, or an outbox.
- Splitting the `scenario-harness` spec.
