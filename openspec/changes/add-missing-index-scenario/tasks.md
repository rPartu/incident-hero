# Tasks

## 1. Ledger behaviour on main

- [x] 1.1 Add the concurrent-retries test to `tests/IncidentHero.IntegrationTests`, as the design's decision 6 describes. Put it in the existing ledger test class if one fits, or in a new `LedgerIdempotencyTests` on the shared lab. It sends 20 `POST /entries` at once with one idempotency key, then checks that every response has the same entry ID and that the balance counts the amount once. Verify:
  - it passes on main, 5 runs in a row;
  - `dotnet build` has no warnings.

## 2. Harness: running docker, the volume name, the Postgres trigger

- [x] 2.1 Extract `Git.Run`'s process code into `ExternalCommand.Run(program, workingDirectory, arguments, standardInput?)`, which still reads stderr alongside stdout and writes the optional input to stdin. `Git.Run` keeps its signature and calls it. Add `LabSettings(string LedgerVolume)` with `LabSettings.Default` (`incident-hero-ledgerdb-data`, with a comment pointing at `AppHost.cs`). Register it in `AddScenarioHarness`, with an optional parameter so tests can pass their own. Add a test in `ScenarioHarness.Tests` that reads `src/IncidentHero.AppHost/AppHost.cs` and fails if it doesn't contain `WithDataVolume("<LabSettings.Default.LedgerVolume>")`. Verify:
  - every existing `ScenarioHarness.Tests` test passes;
  - the new test fails when the default name is changed, and passes again once it's reverted.
- [x] 2.2 Add `PostgresTrigger : ITrigger` (`FileName => "seed.sql"`) as decision 3 describes:
  1. find the container with `docker ps --filter volume=<LabSettings.LedgerVolume>`;
  2. pipe the file to `docker exec -i <container> sh -c '...psql...'`, with `psql` taking the password from the container's `POSTGRES_PASSWORD` (Aspire requires one on local connections too).

  It stops with "start the lab first" when no container matches, lists the containers when more than one does, includes `psql`'s error output when `psql` fails, and reports what it ran. Register it in `AddScenarioHarness`. Add a test that triggers with a random volume name and gets the "start the lab first" message, so the test never reaches a dev lab running on the same machine. Verify:
  - `ScenarioHarness.Tests` passes;
  - with the dev lab running from main, a one-line `seed.sql` such as `SELECT 1;` in a temporary scenario folder runs, and `SELECT nonsense;` fails with Postgres's message.

## 3. Harness: reset wipes the ledger data

- [x] 3.1 Extend `Workspace.Reset` as decision 4 describes:
  1. If `docker ps -a --filter volume=...` lists any container, refuse and change nothing. The message names the container(s), says to stop the lab, and says `docker rm <name>` releases a container left behind by a killed AppHost.
  2. Otherwise remove the workspace, then run `docker volume rm`, treating "no such volume" as success.
  3. If Docker can't be reached, remove the workspace and warn that the ledger data was not checked.

  Update `Program.cs`'s usage comment, and the README's "Running a scenario" section to say that reset also wipes the dev lab's ledger data. Add tests that use a random volume name:
  - reset removes a volume made with `docker volume create`, and the workspace;
  - reset succeeds when the volume doesn't exist.

  Verify the tests pass. Check by hand that reset while the dev lab runs is refused, names the Postgres container, and leaves the workspace and the volume in place.

## 4. The defect and the fix

- [ ] 4.1 Write `scenarios/missing-index/defect.patch` (decision 1). In a scratch copy built with `Workspace.Build` from a placeholder patch:
  - remove `HasIndex(e => e.IdempotencyKey).IsUnique()` from `LedgerDbContext`;
  - run `dotnet ef migrations add RemoveRedundantEntryIndex` through the local tool;
  - leave `GetOrAdd`'s comment alone;
  - export the diff against main as the patch.

  Check that the migration's `Up` drops the index and its `Down` recreates it. Verify:
  - `apply missing-index` builds a workspace whose `dotnet build` has no warnings;
  - the lab starts from it on an existing dev volume, and `\d entries` in `psql` shows no `IX_entries_IdempotencyKey`;
  - `WorkspaceLeakTests` passes for it.
- [ ] 4.2 Write `scenarios/missing-index/fix.patch` (decision 2) on top of the defect:
  - put `HasIndex(...).IsUnique()` back;
  - run `dotnet ef migrations add RestoreEntryIdempotencyIndex`;
  - before the generated `CreateIndex`, add one `migrationBuilder.Sql(...)` that deletes duplicates per `IdempotencyKey`, keeping a settled row if there is one, otherwise the latest by `CreatedAtUtc` then `Id`;
  - put the canary line before the first `diff --git`.

  Verify:
  - `ScenarioPatchTests` passes for missing-index;
  - on a defect database, insert by hand two keys with duplicates:
    - one key with three rows, the middle one settled;
    - one key with two unsettled rows.

    The fix's migration runs, keeps the settled row for the first key and the latest row for the second, and creates the unique index.

## 5. Trigger and regression test

- [ ] 5.1 Write `scenarios/missing-index/seed.sql` (decision 3): `generate_series` rows with neutral values (`import-<n>` keys, `acc-<n mod 5000>` accounts, settled, spread over the past year), then `ANALYZE entries`. Tune the row count, starting at 3 million, against a lab started from the workspace under baseline load. The aim is ledger-api `POST /entries` p95 in the hundreds of milliseconds while the lab stays usable. Record the seed time, the row count and p95 before and after in the change's notes. Verify:
  - `trigger missing-index` reports success;
  - `SELECT count(*) FROM entries` shows the rows;
  - no value names the scenario;
  - in Tempo, check whether ledger-api's DB spans carry the SQL text (`db.query.text`). Record the answer in the notes, and if it's missing, adjust the design's runbook decision and the answer key's evidence to the span name and the duration metric.
- [ ] 5.2 Add `MissingIndexTests` to `tests/Scenarios.RegressionTests` (decision 5):
  - canary on the first line, `[Trait("Scenario", "missing-index")]`, and its own `AppHostFixture`;
  - one `POST /entries`, then 100,000 rows through an `NpgsqlConnection` from `GetConnectionStringAsync("ledgerdb")`, then `ANALYZE`;
  - `EXPLAIN (FORMAT JSON)` of the lookup, asserting no `Seq Scan`/`Parallel Seq Scan` on `entries`, with the plan in the failure message.

  Add `Npgsql` 11.0.0 to `Directory.Packages.props` and reference it from the project. Verify:
  - the test passes on main;
  - in a grading copy of the workspace (the answer key's steps) it fails on the defect with a plan showing the scan, and passes once `fix.patch` is applied;
  - `dotnet build` has no warnings.

## 6. Answer key and runbook

- [ ] 6.1 Write `scenarios/missing-index/answer-key.md` in the same shape as provider-timeouts', with its own canary. It covers:
  - the symptoms and the numbers measured in 5.1;
  - where to look in Grafana, with the exact PromQL and TraceQL;
  - the root cause, including the side effects: double bookings, and the 500s ("Sequence contains more than one element") for any key that has duplicates;
  - the look-alikes it rules out (a slow dependency, load from retries, a slow balance query);
  - the fix, why a fix without the duplicate cleanup is incomplete, and why the cleanup must keep the settled or latest row;
  - how to run, grade and regenerate the scenario.

  Verify:
  - every query in it returns the symptoms with the fault active;
  - the three canaries in the scenario's files differ.
- [ ] 6.2 Write `runbooks/slow-database.md` (decision 7) with `<service>` parameters. It names no scenario, index or fix. Link it from the README's runbooks paragraph. Verify:
  - `WorkspaceLeakTests` passes;
  - each query returns the symptoms with missing-index triggered.

## 7. Verification

- [ ] 7.1 Run the proposal's Check end to end and record the results in the change's notes:
  1. Run `apply missing-index`, start the lab from the workspace, and wait for steady load.
  2. Run `trigger missing-index`. ledger-api p95 climbs to hundreds of milliseconds, and Tempo shows the lookup's DB span taking most of each `POST /entries`.
  3. Apply `fix.patch` in the workspace and restart the lab. The migration runs on the seeded table, which may hold duplicates, and p95 returns to baseline.
  4. Run `reset` with the lab stopped. The workspace and volume are gone, and a lab started from main is clean.

  Also run the full test suite on main (all three test projects) and confirm it is green.
