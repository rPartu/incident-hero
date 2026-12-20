# Tasks

## 1. Regression tests in their own project

- [ ] 1.1 Create `tests/Scenarios.RegressionTests`: an xUnit v3 executable referencing the AppHost, with the integration tests' `Support/` helpers linked as source (`LinkBase="Support"`), the same global usings and `[assembly: CaptureConsole]`, and a `.csproj` comment saying what it holds and that it is never copied into a workspace. Add it to `IncidentHero.slnx`. Verify `dotnet build` has no warnings and `dotnet test --project tests/Scenarios.RegressionTests` runs (with no tests yet)
- [ ] 1.2 Move `ProviderTimeoutsTests` into the new project, tagged `[Trait("Scenario", "provider-timeouts")]`. Update the README's test-project table and the integration project's `.csproj` comment. Verify `dotnet test` runs it from the new project, `-- --filter-trait "Scenario=provider-timeouts"` runs only it, and `IncidentHero.IntegrationTests` no longer contains it

## 2. The clean workspace

- [ ] 2.1 Replace `Worktree` with `Workspace` in `src/ScenarioHarness`:
  - `Build(scenario, folder)`: `git archive` of the allowlist (with `:(exclude)src/ScenarioHarness`) to a temporary tar, unpacked with `TarFile`; then `git apply` of `defect.patch`; then `git init`, the filtered `IncidentHero.slnx`, and one commit as `Lab <lab@localhost>`, "Import the payments lab". A failed step deletes the half-built folder.
  - `Remove(folder)`, which clears read-only attributes before deleting.
  - `apply` builds `../incident-hero-workspace` and prints the commit it used; `reset` removes it.

  Verify by hand:
  - `apply provider-timeouts` gives a folder with no `scenarios/`, `openspec/`, `runbooks/`, README or regression tests, one commit, and an empty `git diff`;
  - `dotnet build` in it has no warnings;
  - a second `apply` is refused;
  - a broken `defect.patch` leaves no folder;
  - `reset` removes it.
- [ ] 2.2 Rewrite `ScenarioPatchTests` to build each scenario's workspace into a temporary folder with `Workspace.Build`, then check that `fix.patch` applies on top, and remove the folder afterwards. Verify it passes, and fails naming the scenario when `defect.patch` is edited so it no longer applies
- [ ] 2.3 Start the lab from the workspace and run `trigger provider-timeouts`. Update the README's "Running a scenario" section for the workspace (its path, that the lab runs from it, that it holds only what an engineer on call would have) and the design if anything differed. Verify the commands run as written and the provider slows to 10 s

## 3. Answer keys, canaries and the leak test

- [ ] 3.1 Rename `scenarios/provider-timeouts/runbook.md` to `answer-key.md` and add the grading steps (copy the workspace, add `tests/Scenarios.RegressionTests`, run it filtered by the scenario's trait). Add canaries (`ANSWER-KEY-CANARY <guid>`, a new GUID for each file): as an HTML comment on the answer key's first line, on a line before the first `diff --git` in `fix.patch`, and as a comment on the regression test file's first line. Update the README's description of a scenario folder. Verify `ScenarioPatchTests` still passes and the three GUIDs differ
- [ ] 3.2 Add `WorkspaceLeakTests` to `ScenarioHarness.Tests`. For each scenario it builds the workspace into a temporary folder and fails, naming the scenario and the file, if:
  - a file is outside the allowlist;
  - a file outside `.git/` contains `ANSWER-KEY-CANARY` or a scenario folder's name;
  - the history isn't exactly one commit;
  - the commit's message or author names a scenario.

  Verify it passes, then fails as described when `scenarios/` is added to the allowlist temporarily, and again when a canary is pasted into a comment in `src/` temporarily. Revert both
- [ ] 3.3 Remove the giveaways: drop the `Title` from `wiremock.json`, and reword the stubbed provider's comment in `AppHost.cs` so it no longer mentions scenario triggers. Verify the leak test passes and, with the lab running and triggered, `GET http://localhost:9091/__admin/mappings` names no scenario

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
- In the planned spec-renaming change, split `scenario-harness` (17 requirements after this change) into areas, per the config rule.
