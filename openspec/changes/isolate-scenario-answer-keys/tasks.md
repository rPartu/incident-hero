# Tasks

## 1. Regression tests in their own project

- [x] 1.1 Create `tests/Scenarios.RegressionTests` and move `ProviderTimeoutsTests` into it in the same step (under xUnit v3 a project with no tests fails `dotnet test` with exit code 8). The project:
  - is an xUnit v3 executable referencing the AppHost;
  - links the integration tests' `Support/` helpers as source (`LinkBase="Support"`);
  - has the same global usings and `[assembly: CaptureConsole]`;
  - has a `.csproj` comment saying what it holds and that it is never copied into a workspace.

  Tag the test class `[Trait("Scenario", "provider-timeouts")]`. Add the project to `IncidentHero.slnx`, and update the README's test-project table and the integration project's `.csproj` comment. Verify:
  - `dotnet build` has no warnings;
  - `dotnet test` runs the test from the new project, and `-- --filter-trait "Scenario=provider-timeouts"` runs only it;
  - `IncidentHero.IntegrationTests` no longer contains it.

## 2. The clean workspace

- [x] 2.1 Add `Workspace.Build(scenario, folder)` to `src/ScenarioHarness`:
  1. `git -c core.autocrlf=false -c core.eol=lf archive` of the allowlist (with `:(exclude)src/ScenarioHarness`) to a temporary tar, unpacked with `TarFile`;
  2. `git init`, then `git apply` of `defect.patch` (init first: see the design's step list);
  3. `IncidentHero.slnx` filtered to the projects present;
  4. one commit as `Lab <lab@localhost>`, "Import the payments lab".

  A failed step deletes the half-built folder and throws a `HarnessException` naming the scenario. Verify by building provider-timeouts into a scratch folder:
  - it has no `scenarios/`, `openspec/`, README or harness, its files use LF line endings, it has one commit, and `git diff` is empty;
  - `dotnet build` in it has no warnings;
  - a broken `defect.patch` leaves no folder.
- [x] 2.2 Add `Workspace.Remove(folder)`, which clears read-only attributes before deleting. Switch the commands: `apply` builds `../incident-hero-workspace`, refuses if the folder exists, and prints the commit it used; `reset` removes it. Delete `Worktree`. Verify by hand that `apply`, a second `apply` (refused), and `reset` behave as described
- [x] 2.3 Rewrite `ScenarioPatchTests` to build each scenario's workspace into a temporary folder with `Workspace.Build`, then check that `fix.patch` applies on top, and remove the folder afterwards. Verify it passes, and fails naming the scenario when `defect.patch` is edited so it no longer applies
- [x] 2.4 Start the lab from the workspace and run `trigger provider-timeouts`. Update the README's "Running a scenario" section for the workspace: its path, that the lab runs from it, and that it holds only what an engineer on call would have. Correct the design if anything differed. Verify the commands run as written and the provider slows to 10 s

## 3. Answer keys, canaries and the leak test

- [x] 3.1 Rename `scenarios/provider-timeouts/runbook.md` to `answer-key.md` and add the grading steps (copy the workspace, add `tests/Scenarios.RegressionTests`, run it filtered by the scenario's trait). Add canaries (`ANSWER-KEY-CANARY <guid>`, a new GUID for each file): as an HTML comment on the answer key's first line, on a line before the first `diff --git` in `fix.patch`, and as a comment on the regression test file's first line. Update the README's description of a scenario folder. Verify `ScenarioPatchTests` still passes and the three GUIDs differ
- [x] 3.2 Remove the giveaways:
  - drop the `Title` from `wiremock.json`;
  - reword the comments that mention scenarios: `AppHost.cs` (two places), `PaymentProviderTests.cs`, `Support/ProviderAdmin.cs`;
  - relabel `<!-- ScenarioHarness -->` in `Directory.Packages.props` as `<!-- Lab tooling -->`.

  Verify `git grep -i scenario` finds nothing in the allowlisted paths except `src/ScenarioHarness`, and, with the lab running and triggered, `GET http://localhost:9091/__admin/mappings` names no scenario
- [x] 3.3 Add `WorkspaceLeakTests` to `ScenarioHarness.Tests`. For each scenario it builds the workspace into a temporary folder and fails, naming the scenario and the file, if:
  - a file sits under a forbidden path. The test keeps its own list: `scenarios/`, `openspec/`, `runbooks/`, `README.md`, `.github/`, `src/ScenarioHarness`, `tests/ScenarioHarness.Tests`, `tests/Scenarios.RegressionTests`;
  - a file outside `.git/` contains `ANSWER-KEY-CANARY`, a scenario folder's name, or the word "scenario" in any letter case;
  - the history isn't exactly one commit;
  - the commit's message or author names a scenario.

  Verify it passes, then fails as described in three deliberate breaks, each reverted afterwards: `scenarios/` added to the allowlist, a canary pasted into a comment in `src/`, and a comment in `src/` mentioning a scenario

## 4. Agent-facing runbooks

- [ ] 4.1 Write `runbooks/slow-dependency.md` from the answer key's symptoms and where-to-look sections: the dashboard symptoms, and the PromQL, LogQL and TraceQL for retries, timeouts, breaker state and calls in flight, with the service and port as parameters. Include how to tell a slow dependency from one that is down or from a slow database. Name no scenario and give no resilience setting or fix. Extend the leak test to fail if any file in `runbooks/` contains a canary or a scenario folder's name, and mention `runbooks/` in the README. Verify the leak test passes, and every query returns the symptoms with provider-timeouts triggered in a lab started from the workspace

## 5. Verification

- [ ] 5.1 Run the proposal's Check end to end and record the results in the change's notes:
  1. Run `apply provider-timeouts` and inspect the workspace: no answer-key paths, one commit, an empty `git diff`.
  2. Start the lab from the workspace and trigger: the answer key's symptoms appear in Grafana.
  3. Grade by hand. The regression tests pass on the main code. In a copy of the workspace with `tests/Scenarios.RegressionTests` added, they fail, then pass once `fix.patch` is applied to the copy.
  4. Run `reset`.

  Verify `dotnet build`, `dotnet format --verify-no-changes`, `dotnet test` and `openspec validate --strict` all pass on the main checkout.

## Workflow follow-up

- Archive the change once it has been reviewed, syncing its scenario-harness delta into the main spec.
- On Windows, when back at the desktop: run `apply provider-timeouts`, start the lab from the workspace, trigger, then `reset`. This checks the two Windows-only behaviours: LF line endings letting the patch apply under `core.autocrlf=true`, and deleting read-only `.git` files.
- In the planned spec-renaming change, split `scenario-harness` (17 requirements after this change) into areas, per the config rule.
