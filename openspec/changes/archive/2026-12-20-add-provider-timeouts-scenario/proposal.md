# Add the scenario harness and the provider-timeouts scenario

## Why
The agent can only be scored on faults with a known root cause, and so far the lab has none. This
change adds the harness that plants a fault and the first scenario to run through it. The
scenario is provider timeouts: a third-party payment provider slows down and the payment service waits on it. It
comes first because it is the most common on-call incident of the five, and because it needs a
provider, which the lab does not have yet.

## What Changes
- **A stubbed payment provider.** A `payment-provider` resource in the AppHost, run as a
  WireMock.Net container through the `WireMock.Net.Aspire` integration, with the image pinned to
  a version. Its stubs are written in C# in the AppHost. payments-api asks it to authorise each
  payment before recording it in the ledger. A trigger changes its delay and errors at runtime
  through WireMock's admin API, with no restart. Like a real third party it sends no telemetry of
  its own, so the only evidence is payments-api's side of the calls. It is the lab's stand-in for
  a third party, not something under test.
- **payments-api calls the provider.** A payment is recorded only after the provider authorises
  it. A provider that is slow or down fails the payment quickly with a 5xx, within a fixed time
  budget, instead of holding the request open.
- **A scenario harness** (one small command):
  - `apply <scenario>` creates a throwaway git worktree from the current commit and applies the
    scenario's defect patch to it. The lab is then started from that worktree.
  - `trigger <scenario>` fires the scenario's trigger against the running lab.
  - `reset` removes the worktree.
- **The provider-timeouts scenario**, in `scenarios/provider-timeouts/`:
  - **Defect patch:** a real bug in payments-api's provider client resilience settings, so that a
    slow provider causes long waits and multiplied retries instead of a quick failure.
  - **Trigger:** adds a delay to the provider stub through WireMock's admin API, above the
    client's intended time budget, under baseline load.
  - **Reference fix:** the minimal correct fix, as a patch that applies on top of the defect.
  - **Regression test:** fails with the defect and passes with the fix. It lives with the other
    tests, so `main` stays green.
  - **Runbook:** symptoms, where to look in Grafana, the root cause and the fix. It is written for
    a human on call, and becomes retrieval material in phase 3.

## Capabilities

### New Capabilities
- `scenario-harness`: what a scenario package contains, how the harness applies a defect in a
  worktree, fires a trigger and resets, and the stubbed provider that scenarios act on.

### Modified Capabilities
- `payments`: a payment is accepted only after the provider authorises it, a slow or failing
  provider gives a fast 5xx rather than a hung request, and each provider call shows in
  payments-api's own telemetry.

## Impact
- New project: the harness command. The AppHost starts the provider with `AddWireMock` and gives
  payments-api a reference to it.
- payments-api: a new HTTP client for the provider, using the same standard resilience handler as
  the ledger client.
- New `scenarios/` folder holding the scenario's patches, trigger definition and runbook.
- Tests: the provider-timeouts regression test, plus checks that the defect and reference-fix
  patches still apply cleanly to the current code, so a later change can't break the scenario
  without CI noticing.
- One new NuGet package in the AppHost: `WireMock.Net.Aspire`. It is built against Aspire 13.6,
  and was checked to build and run with Aspire 17. The harness shells out to `git` for worktrees
  and patches.

## Check
1. Run `apply provider-timeouts`, start the lab from the worktree, and run
   `trigger provider-timeouts`.
2. On the Grafana dashboard, payments-api p95 latency climbs from tens of milliseconds to 10 s and
   most payments fail, and the errors and the circuit breaker's sawtooth match the runbook's
   symptoms.
3. Apply the reference fix in the same worktree and trigger again: payments fail fast with a 5xx,
   and provider calls per payment stay bounded.

## Headline
Moves the claim from impossible to measurable: this is the first fault with a known root cause,
so a diagnosis of it can be scored right or wrong. The reference fix and regression test are what
a future agent PR is checked against.

## Out of scope
- The missing-index and poison-message scenarios (one change each, next).
- Variants v2–v4 of this scenario, and the learning/held-out split.
- Recording telemetry snapshots (alert.json, manifest.json) for replay.
- Alert rules, the agent itself, and automated PR gates.
- Hiding the regression test from the agent. It matters once the agent writes PRs, in phase 4.
