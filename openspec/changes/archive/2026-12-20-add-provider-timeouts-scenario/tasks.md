# Tasks

## 1. Stubbed payment provider

- [x] 1.1 Add `WireMock.Net.Aspire` to `Directory.Packages.props` and the AppHost, and add the `payment-provider` resource: host port 9091, image tag `2.36.0`, and a C# mapping answering `POST /authorize` with 200. Verify the lab starts, `POST http://localhost:9091/authorize` returns 200 straight away, and Loki returns no lines for `{service_name="payment-provider"}`
- [x] 1.2 Add a test class with its own `AppHostFixture` that posts mappings to the provider's admin API: a 10 s delay makes the next `/authorize` take at least 10 s, an error mapping makes it return a 5xx, and a fresh fixture answers 200 with no delay. Verify the tests pass and the rest of the suite stays green

## 2. payments-api calls the provider

- [x] 2.1 Check the two names the design depends on before building on them. Configure the named options `"ProviderClient-standard"` on a throwaway typed client and confirm the settings take effect, with no second handler stacked. Add `AddMeter("Polly")` and confirm the meter name by finding `resilience_polly_strategy_events` in Prometheus after a forced retry. Verify by recording both results in the design's Under the hood section, correcting the design if either name differs
- [x] 2.2 Add `ProviderClient` with `AuthorizeAsync` (it forwards the `Idempotency-Key` header) and its resilience settings block: 1 s per attempt, 3 s total, 2 retries. Reference the provider from payments-api in the AppHost, call it before `RecordEntryAsync`, and map provider failures to a 502 "Payment provider unavailable" with an error log naming the provider. Keep `AddMeter("Polly")` in ServiceDefaults. Verify a posted payment returns 201, WireMock's request log shows one `/authorize` call carrying the key, and the payment's trace in Tempo has a client span to `payment-provider`
- [x] 2.3 Add payment tests: a healthy provider gives 201 after one authorisation; a failing provider gives a 5xx with no payment ID and an unchanged balance; an invalid payment (amount 0, missing key) makes no provider call. Verify they pass with the existing suite
- [x] 2.4 Add the provider-timeouts regression test, which posts the 10 s delay, then one payment with a 10 s client timeout, and asserts a 5xx within 3 s (plus a small margin) and at most 3 `/authorize` requests for its key. Add a telemetry test that polls Tempo until the payment's trace shows 3 client spans to the provider, and Loki until the retry and timeout warnings appear. Verify both pass
- [x] 2.5 Update the README (the new `payment-provider` resource, port 9091, the payment flow now going through the provider) and add a provider-failure request to `requests.http`. Verify the README's run steps still work as written

## 3. Scenario harness

- [x] 3.1 Create the `src/ScenarioHarness` console project in the solution, with `apply <scenario>` and `reset`: `git worktree add --detach ../incident-hero-scenario HEAD`, then `git apply` the scenario's `defect.patch`. `apply` stops when the worktree already exists, and removes the worktree when the patch fails. Verify with a throwaway one-line patch: apply changes only the worktree, a second apply is refused, a broken patch leaves no worktree, and reset removes it
- [x] 3.2 Add `trigger provider-timeouts`, which posts `scenarios/provider-timeouts/wiremock.json` (the 10 s delay mapping, at a higher priority than the default stub) to `http://localhost:9091/__admin/mappings`, and prints that the lab must be started first when the connection is refused. Verify both outcomes against a running and a stopped lab
- [x] 3.3 Add a "Running a scenario" section to the README: apply, start the lab from the worktree, trigger, reset, and run one lab at a time. Verify the commands run as written

## 4. The provider-timeouts scenario

- [x] 4.1 In a scratch worktree, commit the defect (10 s per attempt, 60 s total, 5 retries, 120 s breaker sampling, and the "give the slow provider more time" comment), then the reference fix, and save each `git diff` as `defect.patch` and `fix.patch`. Verify both pass `git apply --check` in order, and that the code with the defect and the fix applied matches main
- [x] 4.2 Add `ScenarioPatchTests`. For each folder under `scenarios/`, it creates a temporary worktree, checks and applies the defect, checks the fix on top, and removes the worktree. Verify it passes, and that it fails naming the scenario when `defect.patch` is edited to no longer apply
- [x] 4.3 Run the regression test with the defect applied in the scenario worktree and confirm it fails. Apply the fix there and confirm it passes. Verify by recording both results in the change's notes for the phase 0 post
- [x] 4.4 Trigger the fault under baseline load and write `runbook.md` from what the lab actually shows:
  - **Symptoms**, with real numbers: p95, error rate, outgoing provider request rate (which falls, because the breaker cuts it off) and the circuit-breaker sawtooth.
  - **Where to look:** the dashboard panels, the Polly events PromQL query, the "Payment provider could not authorise payment" LogQL query, and a payment's trace.
  - **Root cause and fix.**
  - **Look-alikes ruled out:** ledger-api latency, and settlement and queue depth staying healthy.

  Verify by following the runbook from scratch during a second trigger.

## 5. End-to-end check

- [x] 5.1 Run the proposal's check:
  1. Run `apply provider-timeouts`, start the lab from the worktree and run `trigger provider-timeouts`. Confirm payments-api p95 climbs to 10 s, most payments fail, and the errors and the circuit-breaker sawtooth match the runbook.
  2. Apply the reference fix, restart the lab and trigger again. Confirm payments fail fast with a 5xx, and provider calls per payment stay at 3 or fewer.
  3. Run `reset`.

  Verify the main checkout is unchanged, and that `dotnet build`, `dotnet format --verify-no-changes` and `dotnet test` all pass on it

## Workflow follow-up

- Archive the change once the end-to-end check passes, so `scenario-harness` and the `payments` updates move into `openspec/specs/`.
- Separate later change: rename the existing specs to match the projects-based layout (for example `payments` → `payments-api`).
- Next: the missing-index and poison-message scenarios (one change each), then tag `phase-0`.
