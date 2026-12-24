# Add the missing-index scenario

## Why
The harness has one scenario, and it is a dependency fault: the slow part is a third party that
sends no telemetry. A diagnosis score built on one fault type says little, so the second scenario
puts the fault inside the lab's own code and database, where the evidence is different: database
spans and query durations rather than client timeouts. A missing index is the classic case.
Everything works on a small table, and requests slow down as the table grows.

## What Changes
- **The missing-index scenario**, in `scenarios/missing-index/`:
  - **Defect patch:** a new EF Core migration in ledger-api that drops the unique index on
    `entries.IdempotencyKey`. The patch also removes the index from the model and the snapshot.
    Every `POST /entries` looks its key up first (`GetOrAdd`), so each lookup becomes a sequential
    scan of the whole table. The defect is a new migration, not an edit to an old one, so it also
    lands on a lab whose ledger volume already exists, the way a real schema change would.
  - **Trigger:** seeds a large backlog of historical entries into the running lab's ledger
    database, 1.75 million rows, as after a data import. Under baseline load each lookup then scans
    the whole table, ledger-api p95 climbs from a few milliseconds to hundreds, and payments-api's
    calls to the ledger slow down with it. With more rows, or longer, Postgres runs out of CPU and
    payments start to fail.
  - **Reference fix:** a migration that removes any duplicate entries the defect let through,
    then puts the unique index back, with the model and snapshot to match. Without the cleanup the
    index can't be created on a lab that ran with the defect.
  - **Regression test:** fails with the defect and passes with the fix. It lives in
    `tests/Scenarios.RegressionTests`, tagged with the scenario name like the provider-timeouts
    test.
  - **Answer key:** root cause, the telemetry that proves it, the fix, and how to grade. It also
    covers a side effect: without the unique index, a retried entry can be recorded twice, so
    the defect can also cause double bookings.
- **A new trigger kind in the harness:** the trigger runs a SQL file against the lab's Postgres
  container (`seed.sql`, through `docker exec` and `psql`). It is a new `ITrigger` next to the
  WireMock one. `psql` takes the password from the container's own environment, where Aspire put it, so the
  harness never handles it.
- **Reset also wipes the lab's ledger data.** The scenario lab migrates and seeds the same named
  volume as the normal lab, so after a scenario the volume would keep the dropped index, a
  migration `main` does not know about, and millions of seeded rows. `reset` removes that volume
  as well as the workspace, so the next lab start migrates from scratch.
- **A general runbook for a slow database**, in `runbooks/`, written like `slow-dependency.md`:
  how to tell a slow query from a slow dependency, and where database spans and query durations
  show in Grafana. It names no scenario and no fix.

## Capabilities

### New Capabilities
- None.

### Modified Capabilities
- `ledger`: looking up an entry by idempotency key stays fast as the ledger grows. This is the
  behaviour the regression test protects; until now it was an unwritten property of the schema.
- `scenario-harness`: a trigger can seed the lab's database, and reset also removes the lab's
  ledger data. The spec already has 17 requirements; it is split in the planned spec-renaming
  change, not here.

## Impact
- New `scenarios/missing-index/` folder: `defect.patch`, `fix.patch`, `answer-key.md`, `seed.sql`.
- `src/ScenarioHarness`: one new trigger class, its registration, and a volume removal on reset.
  The harness already needs Docker for the lab.
- `tests/Scenarios.RegressionTests`: the missing-index test. `tests/ScenarioHarness.Tests`: the
  patch-applies and leak checks pick up the new scenario on their own; the new trigger gets unit
  tests.
- `tests/IncidentHero.IntegrationTests`: a ledger test that concurrent retries of one entry are
  recorded once.
- `runbooks/`: one new runbook. README: reset now also wipes the dev lab's ledger data.
- No change to the lab's code on `main`. The regression tests reference `Npgsql`, which is already
  in the dependency graph, to query the database directly.

## Check
1. Run `apply missing-index`, start the lab from the workspace, and wait for steady load.
2. Run `trigger missing-index`. On the Grafana dashboard, ledger-api p95 latency climbs from a few
   milliseconds to hundreds. Tempo shows the entry lookup's database span taking most of each
   `POST /entries`.
3. Apply the reference fix in the workspace and restart the lab. The fix's migration puts the
   index back on the seeded table, and latency returns to baseline.
4. Run `reset`. The workspace and the ledger volume are gone, and the normal lab starts clean.

## Headline
Makes the accuracy number mean more: a second fault, of a different category (database), with
different evidence (database spans and query times inside the lab rather than an outside
dependency's timeouts). An agent that only learns "slow means a slow dependency" now gets scored
wrong.

## Out of scope
- The poison-message scenario (next change), and tagging `phase-0`.
- Variants v2–v4 of this scenario, and the learning/held-out split.
- Recording telemetry snapshots for replay.
- Postgres-side telemetry such as `pg_stat_statements` or a Postgres exporter. The evidence comes
  from ledger-api's own database spans and metrics.
- The ledger gap between provider authorisation and ledger recording, and `AccountId` input
  validation. Each is its own future change.
- Splitting the `scenario-harness` spec.
