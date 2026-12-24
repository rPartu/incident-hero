# Keep scenario answer keys out of the agent's reach

## Why
A scenario is only a fair test if the agent has to work the fault out from telemetry and code.
Today the answer is readable wherever the agent would work:
- `apply` makes a git worktree of the whole repo. In that worktree:
  - `git diff` shows the exact lines the defect changed;
  - `scenarios/` holds the reference fix and a runbook naming the root cause;
  - `openspec/` describes the defect and the intended time budget;
  - the regression test asserts the budget;
  - the commit messages narrate the defect.
- The trigger's mapping is titled after the scenario.

A diagnosis made with any of that in reach measures reading, not diagnosing, and the headline
number would be worthless. This change comes now, before the missing-index and poison-message
scenarios, so they start in the new layout instead of being migrated later.

## What Changes
- **BREAKING: `apply` builds a clean workspace instead of a git worktree.** It copies an allowlist
  of paths into a new folder beside the repo, applies the defect patch, then makes it a new git
  repository with a single neutral commit. The allowlist is the services, the AppHost, the shared
  build files, the Grafana provisioning and the test projects the PR gates run, with the solution
  file listing only those projects. Anything not on the allowlist is left out, including files
  added later, so a new answer-key file can't leak by default.
  - The agent sees the bug as ordinary code: no diff and no history.
  - Its pull request is a diff against that one commit.
  - The lab is started from the workspace, so the code it runs is the code the agent can read.
  - `reset` removes the workspace.
- **BREAKING: regression tests move to their own project**, `tests/Scenarios.RegressionTests`,
  which is never exported.
  - CI still runs it on the main code, so "the main code has no planted defects" is still checked.
  - Grading adds it to a copy of the agent's result. The agent can't read the test, edit it or
    write its fix to match it.
  - `ProviderTimeoutsTests` moves there. The integration tests keep only scenario-free checks of
    the lab.
- **Runbooks split into two kinds:**
  - **Agent-facing guides** in a new `runbooks/` folder. They are generic, such as "investigating
    a slow dependency", and are written from the symptoms and where-to-look parts of the scenario
    runbooks. These are what phase 3's runbook retrieval will index.
  - **Each scenario's answer key**, `scenarios/<name>/answer-key.md`, replaces `runbook.md`. It
    holds the root cause, the fix, the look-alikes it rules out, and how to run and regenerate the
    scenario. The name says it is never retrievable.
- **Canary strings.** Each answer-key file (`fix.patch`, `answer-key.md` and the scenario's
  regression tests) carries a unique canary GUID. If one ever shows up in what the agent read or
  wrote, the run read the answer. Canaries also show if a model has memorised the public repo.
- **A leak test** in `ScenarioHarness.Tests`. It builds a workspace for every scenario and fails if:
  - the workspace contains any path from `scenarios/`, `openspec/`, `runbooks/` or the regression
    tests;
  - it mentions scenarios anywhere;
  - its git history has more than one commit;
  - any canary string appears anywhere in it.
- **The small giveaways are removed:**
  - the trigger mapping's title no longer names the scenario;
  - comments in the copied code that mention scenarios are reworded, in the AppHost, two
    integration-test files and the package list;
  - the workspace folder and its commit have neutral names that don't name the scenario.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
- `scenario-harness`:
  - `apply` builds an allowlisted, single-commit workspace instead of a worktree, and `reset`
    removes it.
  - A scenario package holds an answer key, with canaries, instead of a runbook.
  - Regression tests live in their own project, outside the workspace.
  - A new requirement says the workspace holds no part of any answer key, checked by the leak test.
  - A new requirement covers agent-facing runbooks that name no scenario's root cause.

## Impact
- `src/ScenarioHarness`: `Worktree` becomes a workspace builder (an allowlist copy, then
  `git init` and one commit). `apply`, `reset` and the printed instructions change. The scenario
  harness's `trigger` and the trigger files are unchanged, apart from the mapping title.
- `tests/`: a new `Scenarios.RegressionTests` project holding `ProviderTimeoutsTests`. The leak test
  and its canary checks go in `ScenarioHarness.Tests`. `IncidentHero.slnx` lists the new project.
- `scenarios/provider-timeouts/`: `runbook.md` becomes `answer-key.md`; canaries are added to it,
  to `fix.patch` (before the first diff, where `git apply` ignores text) and to the regression
  test. `ScenarioPatchTests` keeps checking the patches.
- New `runbooks/` folder with the first agent-facing guide.
- Comments reworded so the copied code doesn't mention scenarios: `AppHost.cs`,
  `PaymentProviderTests.cs`, `Support/ProviderAdmin.cs` and a label in `Directory.Packages.props`.
- README: the "Running a scenario" section describes the workspace and says which files are the
  answer key. The README stays out of the workspace, because it lists the scenarios.
- No new packages.

## Check
1. Run `apply provider-timeouts`, then look inside the workspace. It has no `scenarios/`,
   `openspec/`, `runbooks/` or regression tests, `git log` shows one commit, and `git diff` is
   empty.
2. Start the lab from the workspace and run `trigger provider-timeouts`. The symptoms in the
   answer key appear in Grafana, as they did from the worktree.
3. Run the regression tests against the main code (they pass), and against a copy of the
   workspace with the regression tests added (they fail, then pass once `fix.patch` is applied).

## Headline
Protects the claim rather than moving it. "Names the correct root cause with evidence from
telemetry" only counts if the root cause wasn't readable. Without this, every number the
evaluation produces would be an upper bound inflated by leaks.

## Out of scope
- The agent's own tools: a file tool rooted at the workspace that rejects paths outside it, no
  shell or network, and logging every tool call (phase 1, with the agent).
- Checking canaries during evaluation runs, and splitting the snapshot manifest so the agent gets
  only the alert and time window (phase 2, with recording and scoring).
- Keeping held-out variants and the unseen scenario in a private repo (phase 2, with the variants).
- Scenario variants, and the missing-index and poison-message scenarios.
- Rewriting the main specs' wording beyond the scenario-harness requirements listed above.
