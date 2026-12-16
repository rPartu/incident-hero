# Add the scenario harness and the provider-timeouts scenario

## Why
The agent can only be scored on faults with a known root cause, and so far the lab has none. This
change adds the harness that plants a fault and the first scenario to run through it. The
scenario is provider timeouts: a third-party payment provider slows down and retries pile up. It
comes first because it is the most common on-call incident of the five, and because it needs a
provider, which the lab does not have yet.

## What Changes
- **A fake payment provider.** A new `payment-provider` service in the AppHost. payments-api asks
  it to authorise each payment before recording it in the ledger. Its latency and error rate are
  set at runtime, so a trigger can slow it down without a restart. It is the lab's stand-in for a
  third party, not something under test.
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
  - **Trigger:** sets the fake provider's latency above the client's intended budget, under
    baseline load.
  - **Reference fix:** the minimal correct fix, as a patch that applies on top of the defect.
  - **Regression test:** fails with the defect and passes with the fix. It lives with the other
    tests, so `main` stays green.
  - **Runbook:** symptoms, where to look in Grafana, the root cause and the fix. It is written for
    a human on call, and becomes retrieval material in phase 3.

## Capabilities

### New Capabilities
- `payment-provider`: the fake provider and its runtime-controllable behaviour (latency, errors).
- `fault-scenarios`: what a scenario package contains and how the harness applies a defect in a
  worktree, fires a trigger and resets.

### Modified Capabilities
- `payments`: a payment is accepted only after the provider authorises it, and a slow or failing
  provider gives a fast 5xx rather than a hung request.

## Impact
- New projects: the fake provider service and the harness command. The AppHost starts the
  provider and gives payments-api a reference to it.
- payments-api: a new HTTP client for the provider, using the same standard resilience handler as
  the ledger client.
- New `scenarios/` folder holding the scenario's patches, trigger definition and runbook.
- Tests: the provider-timeouts regression test, plus checks that the defect and reference-fix
  patches still apply cleanly to the current code, so a later change can't break the scenario
  without CI noticing.
- No new NuGet packages expected. The harness shells out to `git` for worktrees and patches.

## Check
1. Run `apply provider-timeouts`, start the lab from the worktree, and run
   `trigger provider-timeouts`.
2. On the Grafana dashboard, payments-api p95 latency and the provider's request rate climb well
   above the baseline, and the errors match the runbook's symptoms.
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
