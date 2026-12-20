# Notes for the phase 0 post

Results recorded while implementing the change, to draw on when writing it up.

## The regression test separates the defect from the fix (task 4.3)

Run in the scenario worktree (`../incident-hero-scenario`), on top of the commit that added the
patches, with:

```bash
dotnet test --project tests/IncidentHero.IntegrationTests -- --filter-method "IncidentHero.IntegrationTests.ProviderTimeoutsTests.Slow_provider_fails*"
```

| Code | Result | Time | Message |
| --- | --- | --- | --- |
| Defect applied (`apply provider-timeouts`) | Failed | 12 s | payments-api did not answer within 10 s: it is waiting on the slow provider instead of failing fast. |
| Defect, then `fix.patch` applied | Passed | 16 s | |
| Main (no patches) | Passed | | Part of the full suite, every run |

With the fix applied, `git status` in the worktree showed no changes: the defect plus the fix is
exactly the main code.

The 12 s for the failure is the test's own 10 s client timeout plus the AppHost start. With the
defect, the payment itself would have held the request for up to 60 s.

## The patches stay applicable (task 4.2)

`ScenarioPatchTests` passes on the main code. With one context line of `defect.patch` edited, it
fails with:

> Scenario 'provider-timeouts': defect.patch no longer applies to the current code. Regenerate it
> as described in the scenario's runbook. git said: error: patch failed: src/PaymentsApi/Program.cs:38

## What the fault looks like under baseline load (task 4.4, first run)

The lab ran from the scenario worktree with the load generator at 20 payments/s. Each lab got
5 minutes of baseline, then `trigger provider-timeouts`, then one Prometheus sample a minute.
Rates are over 5 minutes unless marked 1m.

| Signal | Baseline | Defect, triggered | Fix, triggered |
| --- | --- | --- | --- |
| payments-api p95 | 21 ms | 10 s from the first minute (the histogram's top bucket, so ">= 10 s") | 5 ms |
| payments-api 5xx rate | 0 | 14% at 1 min, about 96% from 5 min | 20% at 1 min, 100% from 5 min |
| Payments slower than 10 s | none | about 5% (0.86 of 18/s), the rest fail in under 5 ms | none |
| Provider calls (1m rate) | 20/s | 15.7/s, then 0.05-11/s in bursts | 2/s, then a steady 0.17/s |
| Provider calls in flight | 1 | 1-2, spiking to about 200 when the breaker closes | 1 |
| Polly `OnTimeout` per minute | 0 | 777, 518, then 3 while open, 244-543 in bursts | 119, then a steady 10 |
| Polly `OnCircuitOpened` per minute | 0 | 2-7, with `OnCircuitClosed` about every 2 minutes | a steady 10, never closes |
| ledger-api p95 | 5 ms | 5 ms | 5 ms |
| settlement and dead-letter queues | 0 | 0 | 0 |

What this shows, against the design's expectations:
- The circuit breaker opens within the first minute in both labs, so the provider call rate falls
  well below the baseline instead of climbing to "up to 6 times the payment rate".
- The defect shows as a sawtooth: the breaker stays open most of the time (fast 502s), but every
  couple of minutes it closes, about 200 calls pile up for 10 s each, and they all time out.
- p95 can't show "tens of seconds": the default histogram's top bucket is 10 s, so p95 reads
  exactly 10 s once more than 5% of payments pass it.
- The fix doesn't make payments succeed while the provider is down: it makes them fail fast
  (p95 5 ms) with no slow tail and no pile-ups.

## Following the runbook during a second trigger (task 4.4)

The defect lab was restarted (which clears the trigger), given 3 minutes of baseline and triggered
again. Every query in `runbook.md` was run as written, 6 minutes after the trigger:

- Dashboard: payments-api p95 10 s, error rate 95%, request rate 19.8/s; ledger-api p95 5 ms;
  both queues at 0.
- Polly events in the last minute: `OnTimeout` and `OnRetry` 343, `OnCircuitOpened` 5,
  `OnCircuitHalfOpened` 4.
- Calls to the provider 6.6/s in the last minute (20/s at the baseline).
- Logs: 5,507 "Payment provider could not authorise payment" lines in 5 minutes, all
  `BrokenCircuitException`; 1,636 timed-out attempts, every one naming `'00:00:10'`.
- Traces: 200 payments slower than 9 s in 10 minutes, the longest 20.3 s, each showing 10 s client
  spans to port 9091 ending in `TaskCanceledException`.

Before the trigger, the same queries showed only `PipelineExecuting`, 20 provider calls a second,
and no "could not authorise" lines.

## End-to-end check (task 5.1)

The proposal's check, run in one pass on the committed code.

1. `apply provider-timeouts`, start the lab from the worktree, 3 minutes of baseline,
   `trigger provider-timeouts`, then 6 minutes:

   | Signal | Baseline | Defect, triggered |
   | --- | --- | --- |
   | payments-api p95 | 22 ms | 10 s |
   | payments-api error rate | 0 | 95.5% |
   | ledger-api p95 | 5 ms | 5 ms |
   | Queues | 0 | 0 |
   | Polly per minute | `PipelineExecuting` only | `OnTimeout`/`OnRetry` 289, `OnCircuitOpened` 8, `OnCircuitClosed` 1 |
   | Slowest payment trace | | 30.5 s, built from 10 s client spans to the provider |

   Every runbook query showed what the runbook says. WireMock's request log: 6,091 payments reached
   the provider, 5,463 with 1 call, 571 with 2, 56 with 3 and 1 with 4.

2. Stopped the lab, applied `fix.patch` in the worktree (the command in the runbook), started the
   lab again, 3 minutes of baseline, triggered, then 6 minutes:
   - payments-api p95 5 ms, error rate 100%, ledger and queues unchanged.
   - Polly: a steady 10 `OnTimeout`, `OnCircuitOpened` and `OnCircuitHalfOpened` a minute, and no
     `OnCircuitClosed`: the breaker stays open.
   - 5 payments sent by hand: all 502, each in about 6 ms.
   - WireMock's request log: 3,804 payments reached the provider, 3,766 with 1 call, 22 with 2 and
     16 with 3. None made more than 3.

3. `reset` removed the worktree.

Both labs had 20 payments a second from the load generator.

## The harness's own scenarios, checked by hand (tasks 3.1-3.3)

The harness commands are checked by running them, not by tests in CI: a test would need a second
git repository and a running lab.

| Spec scenario | How it was checked | Result |
| --- | --- | --- |
| Apply provider-timeouts | `apply` with a throwaway one-line patch, then with the real `defect.patch` (tasks 3.3, 4.3, 5.1) | exit 0; the worktree had the patch, the main checkout had no changes |
| A worktree already exists | a second `apply` | refused with "Run reset first.", exit 1; the worktree was unchanged |
| Defect patch does not apply | `apply` with a deliberately broken patch | error naming the scenario, exit 1; no worktree left |
| Unknown scenario or command | `apply` of a missing scenario, and an unknown command | a clear error naming it, and the usage |
| Trigger provider-timeouts | `trigger` with the lab running | the provider went from about 10 ms to 10.0 s per authorisation; a second trigger kept one copy of the mapping |
| Lab not running | `trigger` with the lab stopped | "The lab isn't running...", exit 1 |
| Reset after a scenario | `reset` after applying, and after applying the fix in the worktree | the worktree was gone; the main checkout was unchanged |

## The main code has no planted defects

- The full test suite passes on the main code, including the provider-timeouts regression test
  and `ScenarioPatchTests` (19 tests after verification).
- Every lab run above started with a healthy baseline before the trigger: payments-api p95 of
  21-22 ms, no errors, 20 provider calls a second, only `PipelineExecuting` in Polly's events, and
  no "could not authorise" log lines.
- `defect.patch` followed by `fix.patch` leaves no difference from the main code.

## Tests added after verification

Verification found two spec conditions with no assertion. Both are now tested, and both checks
were shown to fail against a deliberately broken payments-api that recorded and published a
payment the provider had refused:
- `ProviderTimeoutsTests` asserts the slow-provider payment leaves no ledger entry ("The failed
  payment reached the ledger.").
- `PaymentAuthorisationTests` asserts a payment the provider refused publishes no PaymentAccepted
  event ("Expected only the healthy payment's PaymentAccepted event, but 2 were published.").

## Harness restructured during code review

The `trigger` command's `switch` on scenario names became one `ITrigger` per kind of trigger,
registered through DI and picked by the trigger file in the scenario's folder; `trigger.json`
became `wiremock.json`. Checked against the built harness:
- with no arguments, `trigger ../x`, `trigger nope` and `trigger provider-timeouts` with the lab
  down, it exits 1 with the usage line, "isn't a scenario name", "No scenario 'nope'" and "The lab
  isn't running" respectively;
- `apply provider-timeouts` created the worktree with the defect, and a second `apply` was refused;
- with the lab running from the worktree, `trigger provider-timeouts` took the provider from an
  immediate answer to 10.0 s, and triggering again left 2 mappings (the default stub and the
  trigger's), not 3;
- `reset` removed the worktree, and a second `reset` found nothing to remove.

`TriggerCommandTests` (9 tests) cover choosing the trigger without git or the lab.

## Tests split by kind during code review

The single test project became two: `tests/IncidentHero.IntegrationTests` (the AppHost test
classes, with their helpers in `Support/`) and `tests/ScenarioHarness.Tests` (`TriggerCommandTests`
and `ScenarioPatchTests`, which need git but not Docker).

## Integration test helpers shared during code review

The integration tests' repeated code moved to `Support/`: one polling helper (`Eventually`), the
Loki and Tempo queries (`Telemetry`), and the payments request builder and response records
(`Payments`, which also replaces `!` with `Assert.NotNull`). `SettlementDeadLetterTests` now uses the
services' own queues, waiting for them to be declared instead of declaring its own copy. The full
suite passed twice in a row, and the publish-count assertion still failed ("but 2 were
published") against a payments-api changed to publish on a provider failure.

## Tests moved to xUnit v3 during code review

Both test projects moved from xUnit 2.9.3 on VSTest to xUnit v3 on Microsoft.Testing.Platform
(`global.json` opts `dotnet test` in). Fixtures return `ValueTask`, every async call in a test passes
`TestContext.Current.CancellationToken` (the `Support/` helpers read it themselves), and
`[assembly: CaptureConsole]` keeps the lab's console logs out of the runner's output: 22,444 lines
before, 9 after. A deliberately failing assertion still printed its test name, values and stack.

## Read-only test classes share one lab

`PaymentTests`, `TelemetryTests` and `SettlementDeadLetterTests` never change the stubbed provider,
so they share one lab through the `SharedLab` collection fixture; the three classes that change
the provider keep their own. A run now starts 4 labs instead of 6. On this 4-core machine xUnit
already ran at most 4 labs at once, so the peak stayed at 16 containers; the full integration run
took 1 min 3 s and 1 min 9 s, against 49 s to 1 min 32 s before (the timings vary run to run).
