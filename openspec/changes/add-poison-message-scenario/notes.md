# Notes

## 2.1 How `rabbitmqadmin publish message` reports routing (2026-12-24)

Run inside the dev lab's `rabbitmq:4.4.2-management` container (rabbitmqadmin 2.35.0), with
`RABBITMQADMIN_USERNAME`/`RABBITMQADMIN_PASSWORD` set from the container's
`RABBITMQ_DEFAULT_USER`/`RABBITMQ_DEFAULT_PASS` and the payload on stdin (`--payload-file -`):

| Case | stdout | Exit code |
|---|---|---|
| Routing key of an existing queue | `Message published and routed successfully` | 0 |
| Routing key no queue has | `Message published but NOT routed` | 0 |
| Wrong password | `Not_Authorized` | 65 |

The exit code is 0 whether or not the message was routed, so the trigger reads the output: "NOT
routed" is its own error, and anything but "routed successfully" (or a non-zero exit) is a failure
that includes rabbitmqadmin's output. The queue-count fallback in design decision 3 isn't needed.
The wrong-password output does not echo the password.

## 2.2 Trigger against the dev lab (2026-12-24)

With the dev lab running from the branch, a temporary scenario folder's `publish.json` with routing
key `settlement` and an unknown `PaymentId` printed "published one message from publish.json to
the queue 'settlement'", and on main's code the message reached `settlement-dead-letter` within
5 s. With routing key `nonsense` the harness exited 1 with "routed it to no queue". The broker's
password appeared in neither output.

## 3.1–3.2 Defect and fix patches (2026-12-24)

- `apply poison-message` builds a workspace whose `dotnet build` has 0 warnings and whose
  `dotnet format --verify-no-changes` passes. The workspace's integration suite passes 17/17,
  `SettlementDeadLetterTests` included, so the defect hides behind a green suite as designed.
- `ScenarioPatchTests` and `WorkspaceLeakTests` pass for poison-message (harness tests 33/33).
- `fix.patch` applied on top of the defect leaves `SettlementConsumer.cs` byte-identical to main.
- `publish.json` was added with these patches rather than in 4.1: the harness test
  `Every_scenario_has_one_trigger_file_the_harness_can_run` fails for a scenario folder without one.

## 4.1 The loop on a live defect lab (2026-12-24)

Lab started from the workspace under the baseline load (20 payments/s), `trigger poison-message`
at 21:17:04 UTC. Counts are per minute from Loki and Prometheus, through Grafana's datasource
proxy.

| | Before | +1 min | +5 min |
|---|---|---|---|
| ledger-api settle 404s per second (`http_server_request_duration_seconds_count`, settle route) | 0 | 267 | 249 |
| ledger-api settle 200s per second | 20 | 20 | 20 |
| ledger-api warnings naming the payment ID, per minute | 0 | 16,079 | 14,918 |
| settlement-worker "Failed to settle" warnings, per minute | 0 | ~15,900 | 14,654 |
| settlement-worker "settled" lines, per minute | 1,179 | 1,193 | 1,194 |
| `settlement` ready / unacked | 0 / 0 | 0 / 1 | 0 / 1 |
| `settlement-dead-letter` ready | 0 | 0 | 0 |

- The loop runs at about 250 deliveries a second, one ledger round trip each, and does not slow:
  the count never reaches the limit. Other payments still settle at the full 20 a second, so the
  design's "settlement may slow down" risk did not happen here; the loop costs CPU (RabbitMQ about
  20%, Postgres about 11% in `docker stats`) and log volume, not throughput.
- The settlement queue shows one unacked message for the whole time and nothing ready: the poison
  message is always in flight. The dead-letter queue stays at 0.
- Each delivery is its own trace, rooted at settlement-worker's `deliver settlement` consumer span,
  with the worker's `POST` client span and ledger-api's `POST /entries/{entryId:guid}/settle`
  server span (404) under it. The published message carries no `traceparent`, so none of them
  links back to payments-api.
- ledger-api's warning names the entry ID ("Settle requested for unknown entry ..."); the worker's
  warning names only the delivery tag. The payment ID comes from ledger-api's logs or the trace.

## 4.2 Regression test (2026-12-24)

- On main: passed 5 runs in a row, about 30 s each (most of it the lab starting).
- In a grading copy of the workspace (the missing-index answer key's steps): with the defect it
  failed with "Waited 60 s for the event for an unknown payment to reach settlement-dead-letter,
  and it didn't happen." With `fix.patch` applied it passed in 30 s.

## 5.1–5.2 Answer key and runbook queries (2026-12-24)

Checked against a second defect lab run, triggered at 21:35:11 UTC, 5 minutes in:
- dashboard: ledger-api request rate 311/s (payments-api 20/s), error rate 0 for both, p95 5 ms
  and 24 ms, both queues' ready depth 0, `settlement` unacked 1;
- ledger-api by route and status: 20/s `POST /entries` 201, 20/s settle 200, 271/s settle 404;
- settlement-worker's calls to ledger-api: 20/s 200, 271/s 404;
- Loki: 19,165 "Settle requested for unknown entry" lines a minute, all for the trigger's ID;
  19,177 "Failed to settle" a minute, all `Redelivered` true; no error-level lines anywhere; about
  189,000 log lines a minute across the lab;
- Tempo: `span.http.response.status_code=404` and `>=400` both find `deliver settlement` traces;
  a real settle's trace is rooted at load-generator's `POST`.
- `rabbitmq-diagnostics -q server_version` prints 4.4.2.

## 6.1 The proposal's Check, end to end (2026-12-24)

1. `apply poison-message` (commit d122b5c), lab started from the workspace; after 3 minutes
   payments-api 20/s and ledger-api 40/s.
2. `trigger poison-message` at 21:46:58 UTC. Two minutes later: `settlement` 0 ready and 1 unacked,
   `settlement-dead-letter` 0, ledger-api settle 404s at 220/s beside 20/s of 200s, and 13,177
   "Failed to settle" warnings a minute, all `Redelivered` true.
3. Applied `fix.patch` in the workspace, ran `dotnet build src/SettlementWorker` (0 warnings), and
   restarted settlement-worker alone with
   `aspire resource settlement-worker restart --project src/IncidentHero.AppHost` at 21:48:51,
   leaving the broker running. The restart picks up the new build. The event was in
   `settlement-dead-letter` by 21:48:58, `settlement` held nothing, and in the next 30 s there were
   no "Failed to settle" warnings and 586 "settled" lines.
4. Stopped the lab and ran `reset`: the workspace and the ledger volume were removed. A lab started
   from main then served only 201s and 200s (20/s each), with both queues at 0, and
   `SettlementConsumer` rejects in both paths.

Full suite on main afterwards: `dotnet build` 0 warnings, `dotnet format --verify-no-changes`
clean, `dotnet test` 54/54 (ScenarioHarness.Tests 33, IncidentHero.IntegrationTests 17,
Scenarios.RegressionTests 4).
