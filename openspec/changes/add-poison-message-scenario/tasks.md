# Tasks

## 1. Lab: pinned RabbitMQ image and the dev lab's label

- [x] 1.1 In `AppHost.cs`, pin RabbitMQ with `.WithImageTag("4.4.2")` before `.WithManagementPlugin()` (decision 5), and, outside the Testing environment, add `.WithContainerRuntimeArgs("--label", "incident-hero.lab=dev")` (decision 4), each with a one-line comment saying why. Add `BrokerLabel` to `LabSettings`, with `LabSettings.Default` set to `incident-hero.lab=dev`, and extend the existing AppHost-matches-`LabSettings` test to check the label too. Verify:
  - the dev lab starts, and `docker inspect` shows image `rabbitmq:4.4.2-management` and the label on the RabbitMQ container;
  - a lab started by the integration tests has no such label;
  - the full integration suite passes, `SettlementDeadLetterTests` included.

## 2. Harness: the RabbitMQ trigger

- [x] 2.1 Check by hand, with the dev lab running, what `rabbitmqadmin --non-interactive publish message --routing-key settlement --payload-file -` prints inside the container for a routed message and for an unknown routing key, using the container's `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS`. Record both outputs and the exit codes in the change's notes, and choose between parsing `routed` and the queue-count fallback (decision 3).
- [x] 2.2 Add `RabbitMqTrigger : ITrigger` (`FileName => "publish.json"`) as decision 3 describes:
  1. read `routingKey` and `payload` from the file with `System.Text.Json`, and fail with a clear message if either is missing;
  2. find the container with `docker ps --filter label=<LabSettings.BrokerLabel>`;
  3. pipe the payload's raw JSON to `docker exec -i <container> sh -c '...rabbitmqadmin...' sh <routingKey>`.

  It stops with "start the lab first" when no container matches, lists the containers when more than one does, fails when the message was not routed, includes `rabbitmqadmin`'s error output when it fails, and reports what it published and to which queue. Register it in `AddScenarioHarness`. Add a test that triggers with a random label and gets the "start the lab first" message. Verify:
  - `ScenarioHarness.Tests` passes;
  - with the dev lab running from main, a `publish.json` in a temporary scenario folder lands one message on `settlement`, and one with routing key `nonsense` fails saying it wasn't routed;
  - the password appears in no output, with and without errors.

## 3. The defect and the fix

- [x] 3.1 Write `scenarios/poison-message/defect.patch` (decision 1): in `SettlementConsumer`, the general `catch (Exception ex)` block calls `BasicNackAsync(args.DeliveryTag, multiple: false, requeue: true, stoppingToken)`, and the class comment says unreadable messages are rejected and other failures are nacked for a retry, without the sentence about RabbitMQ 4.3. Fix the comment in `SettlementDeadLetterTests` that says the worker "nacks" (on main, not in the patch). Verify:
  - `apply poison-message` builds a workspace whose `dotnet build` has no warnings and whose `dotnet format --verify-no-changes` passes;
  - the integration suite passes in the workspace, `SettlementDeadLetterTests` included;
  - `WorkspaceLeakTests` passes for it.
- [x] 3.2 Write `scenarios/poison-message/fix.patch` (decision 2) on top of the defect: back to `BasicRejectAsync(args.DeliveryTag, requeue: true, stoppingToken)` and the original comment, with the canary line before the first `diff --git`. Verify:
  - `ScenarioPatchTests` passes for poison-message;
  - the fixed workspace's code matches main's `SettlementConsumer` exactly.

## 4. Trigger file and regression test

- [ ] 4.1 Write `scenarios/poison-message/publish.json` (decision 3) with routing key `settlement` and a `PaymentId` from a fresh GUID. No value names the scenario. (Written with 3.1, because the harness tests require every scenario folder to have a trigger file.) Against a lab started from the workspace under baseline load, run `trigger poison-message` and record in the notes:
  - the redelivery rate (settlement-worker warnings per second for that payment ID in Loki) after 1 and 5 minutes;
  - `settlement-dead-letter` depth (stays 0) and the settlement queue's ready and unacked counts;
  - settlement throughput and the time from payment to settled for other payments, before and during the loop;
  - whether ledger-api's 404s and the worker's warnings share a trace per delivery.

  If the loop stops other payments settling, or makes the lab unusable, note it and adjust the design's risks before going on.
- [ ] 4.2 Add `PoisonMessageTests` to `tests/Scenarios.RegressionTests` (decision 6):
  - canary on the first line, `[Trait("Scenario", "poison-message")]`, and its own `AppHostFixture`;
  - wait for both queues, publish `{"PaymentId":"<new GUID>"}` to `settlement` over AMQP, wait with `Eventually` for that body in `settlement-dead-letter`;
  - make one payment through payments-api and wait for ledger-api to report it settled.

  Verify:
  - the test passes on main, 5 runs in a row;
  - in a grading copy of the workspace (the answer key's steps) it fails on the defect with `Eventually`'s timeout message, and passes once `fix.patch` is applied;
  - `dotnet build` has no warnings.

## 5. Answer key, runbook and README

- [ ] 5.1 Write `scenarios/poison-message/answer-key.md` in the same shape as the other two, with its own canary. It covers:
  - the symptoms and the numbers measured in 4.1;
  - where to look in Grafana and the RabbitMQ management UI, with the exact LogQL and PromQL;
  - the root cause, the RabbitMQ 4.3 change behind it, and why the unreadable-message path still works;
  - the misleading evidence (ledger-api's 404s) and the look-alikes it rules out (a ledger outage, a consumer that is down, consumer lag);
  - the reference fix and the grading of the other fixes in decision 2;
  - how to run, grade and regenerate the scenario, and to stop the lab after the check.

  Verify:
  - every query in it returns the symptoms with the fault active;
  - the three canaries in the scenario's files differ.
- [ ] 5.2 Write `runbooks/failing-messages.md` (decision 7) with `<queue>` and `<service>` parameters. It names no scenario, file or fix. Link it from the README's runbooks paragraph, and change the README's poison-message row to "One bad message keeps failing and is never set aside". Verify:
  - `WorkspaceLeakTests` passes;
  - each query returns the symptoms with poison-message triggered.

## 6. Verification

- [ ] 6.1 Run the proposal's Check end to end and record the results in the change's notes:
  1. Run `apply poison-message`, start the lab from the workspace, and wait for steady load.
  2. Run `trigger poison-message`. `settlement-dead-letter` stays at 0 while settlement-worker's warnings and ledger-api's 404s for one payment ID climb by many a second, past 5 deliveries.
  3. Apply `fix.patch` in the workspace, run `dotnet build` on settlement-worker, and restart settlement-worker only from the Aspire dashboard, so the broker and its looping message stay. (If the dashboard's restart doesn't pick up the new build, note it and the way that works.) Within seconds the message is in `settlement-dead-letter` and the warnings stop.
  4. Run `reset` with the lab stopped. The workspace is gone, and a lab started from main is clean.

  Also run the full test suite on main (all three test projects) and confirm it is green.
