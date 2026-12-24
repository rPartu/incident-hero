# Rename the specs after their projects and split scenario-harness

## Why
The config says capabilities map to projects and a project's spec is split into areas once it
passes about 10 requirements. The specs don't follow either rule yet:
- Four specs are named after features, not projects: `payments`, `ledger`, `settlement` and
  `load-generation`.
- `telemetry` and `quality-gates` belong to no single service, so they belong under
  `infrastructure/`.
- `scenario-harness` holds 19 requirements on four different subjects, and the next scenario
  (poison message) would make it longer still.

This change was deferred twice, by add-provider-timeouts-scenario and by
isolate-scenario-answer-keys, so that it could be done once with nothing else in flight. It comes
now, after add-missing-index-scenario and before poison-message, so the next scenario writes its
deltas against the final layout.

## What Changes
Only spec files move. Every requirement and scenario keeps its exact wording. No code, test,
scenario, runbook or CI file changes, and no behaviour changes.

- **Renames to project names:**

  | Today | After |
  |---|---|
  | `payments` | `payments-api` |
  | `ledger` | `ledger-api` |
  | `settlement` | `settlement-worker` |
  | `load-generation` | `load-generator` |
  | `telemetry` | `infrastructure/telemetry` |
  | `quality-gates` | `infrastructure/quality-gates` |

- **`scenario-harness` is split into four areas.** Each requirement goes to one area, in its
  current order:

  | Area | Requirements |
  |---|---|
  | `scenario-harness/packages`: what a scenario is | A scenario is a complete fault package; The main code has no planted defects; The regression test separates the defect from the fix; Scenario patches stay applicable; Each scenario has an answer key (5) |
  | `scenario-harness/commands`: apply, trigger, reset | Applying a scenario plants its defect in a clean workspace; Triggering a scenario sets off its fault in the running lab; A trigger can seed the lab's database; Resetting removes the scenario workspace; Resetting discards the lab's ledger data (5) |
  | `scenario-harness/payment-provider`: the stub | The stubbed provider can be slowed or failed while the lab runs; The stubbed provider starts healthy; The stubbed provider sends no telemetry (3) |
  | `scenario-harness/answer-key-isolation`: keeping the answer out of reach | The workspace holds no part of any answer key; Nothing the agent can reach names the scenario; Answer-key files carry a canary; The test suite catches answer-key leaks; Regression tests run outside the workspace; Agent-facing runbooks name no scenario's answer (6) |

- The old spec files are retired when the change is archived, since every requirement leaves
  them. The top-level `scenario-harness/spec.md` goes too: its Purpose is shared out among the four
  areas.

## Capabilities

### New Capabilities
- `payments-api`: what `payments` covers today, under the project's name.
- `ledger-api`: what `ledger` covers today.
- `settlement-worker`: what `settlement` covers today.
- `load-generator`: what `load-generation` covers today.
- `infrastructure/telemetry`: what `telemetry` covers today.
- `infrastructure/quality-gates`: what `quality-gates` covers today.
- `scenario-harness/packages`: what a scenario package holds and the checks that keep it usable.
- `scenario-harness/commands`: the apply, trigger and reset commands.
- `scenario-harness/payment-provider`: the stubbed payment provider that triggers act on.
- `scenario-harness/answer-key-isolation`: keeping each scenario's answer out of the agent's reach.

### Modified Capabilities
None change behaviour. These seven lose every requirement to the capabilities above and are
retired: `payments`, `ledger`, `settlement`, `load-generation`, `telemetry`, `quality-gates` and
`scenario-harness`.

## Impact
- `openspec/specs/`: seven spec files are replaced by ten, with the same 46 requirements.
- `openspec/changes/archive/`: untouched. Archived changes keep the names they were written with.
- Nothing outside `openspec/` names a spec path, so no code, test, README or CI file changes. The
  workspace already leaves out `openspec/`, so the leak test is unaffected.
- No new packages.

## Check
1. `openspec list --specs` shows the ten capabilities above, with the counts in the tables, and
   none of the old names.
2. A script comparing every requirement block on main with the specs after archiving finds the
   same 46 blocks, word for word.
3. `openspec validate --all --strict` passes, and the lab still builds, starts and passes
   `dotnet test`, since no code changed.

## Headline
Neither moves nor protects the claim directly. It keeps the specs that the claim rests on
readable, so the next scenarios and the agent's own specs land in a layout that scales.

## Out of scope
- Any change to a requirement's wording, including requirements that would read better split or
  merged. Those go in the change that needs them.
- Changes to the config's rules. The layout follows them as written.
- Renaming archived changes or rewriting the spec names they mention.
- Splitting any other spec. None passes 7 requirements.
- The poison-message scenario.
