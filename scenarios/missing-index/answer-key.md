<!-- ANSWER-KEY-CANARY eeb37e35-c715-4eb4-a4be-cd45ea5d93b2 -->
# Answer key: payments slow because the ledger scans its whole table

This is the answer to the missing-index scenario: what an investigator should find, the root
cause and the fix, and how to grade a proposed fix. It never goes into the workspace the
investigator gets (see the README's "Running a scenario"). The line at the top is a canary: if it
turns up anywhere an investigator can read, this file leaked.

After a large import of historical entries, recording a payment slows down. Nothing fails at
first. Every `POST /entries` to ledger-api spends hundreds of milliseconds in one database query,
and payments-api waits on it.

The numbers below come from the lab at its baseline load of 20 payments a second, on a 4-core
machine, with 1.75 million entries seeded by the trigger. The fault is CPU-bound, so the numbers
depend on the machine (see "Running this scenario").

## Symptoms

On the **Incident Hero overview** dashboard (Grafana, <http://localhost:3000>). The panels use
5-minute rates, so give them 3-5 minutes to settle:

| Panel | Healthy | During the incident |
| --- | --- | --- |
| p95 latency, ledger-api | about 5 ms | **0.2-0.6 s**, after a first spike to about 1 s in the first 2-3 minutes |
| p95 latency, payments-api | about 23 ms | **0.2-0.6 s**: ledger-api's time plus its own |
| Error rate, both services | 0 | **0**: everything still succeeds, just slowly |
| Request rate | 20/s payments-api, 40/s ledger-api | unchanged |
| Queue depth, `settlement` and `settlement-dead-letter` | 0 | unchanged |

Postgres uses 3 of the 4 cores (`docker stats`), against almost nothing before. The lab doesn't
export Postgres's own metrics, so this shows only from outside the lab's telemetry.

Only one of ledger-api's routes is slow. `POST /entries` (recording an entry) takes the time, while
`POST /entries/{entryId:guid}/settle` (settling one) stays at about 20 ms, although both run
database queries.

## Where to look

### Metrics (Grafana Explore, Prometheus)

ledger-api's latency per route. Recording is slow and settling is not:

```promql
histogram_quantile(0.95, sum by (le, http_route) (rate(http_server_request_duration_seconds_bucket{service_name="ledger-api"}[5m])))
```

How long ledger-api's database operations take. It moves with ledger-api's latency, from about 5 ms
to 0.2-0.6 s, so the time is in the database:

```promql
histogram_quantile(0.95, sum by (le) (rate(db_client_operation_duration_seconds_bucket{service_name="ledger-api"}[5m])))
```

Database operations in flight, and the connections ledger-api holds. Both swing up as queries
queue behind each other: 2-48 operations and 13-51 connections, against 0-1 and a handful when
healthy:

```promql
sum(db_client_operation_npgsql_executing{service_name="ledger-api"})
```

```promql
sum(db_client_connection_count{service_name="ledger-api"})
```

payments-api's calls, per port it calls. Only the calls to ledger-api are slow. The payment
provider (port 9091) stays at about 5 ms:

```promql
histogram_quantile(0.95, sum by (le, server_port) (rate(http_client_request_duration_seconds_bucket{service_name="payments-api"}[5m])))
```

The database metric has no label for the query, so it can't say which query is slow. The logs and
traces can.

### Logs (Grafana Explore, Loki)

There are no errors or warnings in any service. That is part of the picture: nothing is failing.

EF Core logs every command it runs, with how long it took. The commands that took 100 ms or more:

```logql
{service_name="ledger-api"} |~ "Executed DbCommand \\([0-9][0-9,]{2,}ms\\)"
```

About 1,000 a minute, and all of them are the same query:

```sql
SELECT e."Id", e."AccountId", e."AmountMinor", e."CreatedAtUtc", e."Currency", e."IdempotencyKey", e."SettledAtUtc", e."Status"
FROM entries AS e
WHERE e."IdempotencyKey" = @entry_IdempotencyKey
LIMIT 2
```

**That query is the evidence.** It looks up an entry by its idempotency key. It runs once for
every entry recorded, and takes 200-400 ms, while the `INSERT` after it and the settle path's
lookup by `Id` take a few milliseconds.

### A payment's trace (Grafana Explore, Tempo)

Database spans that took more than 200 ms:

```traceql
{resource.service.name="ledger-api" && span.db.system.name="postgresql" && duration > 200ms}
```

Or, by the query text:

```traceql
{span.db.system.name="postgresql" && span.db.query.text=~".*IdempotencyKey.*" && duration > 200ms}
```

Open one. A payment's trace runs load-generator → payments-api `POST /payments` → ledger-api
`POST /entries`. Under that are two `postgresql` spans: the lookup, about 200 ms of the request's
230 ms, then the `INSERT`, 5-20 ms. The span's name says only `postgresql`. Its `db.query.text`
attribute holds the query.

### Confirming it in the code and the database

The query filters on `IdempotencyKey`, so the next question is whether anything indexes that
column. In the workspace:
- `src/LedgerApi/Data/LedgerDbContext.cs` declares indexes on `AccountId` and `CreatedAtUtc`, and
  none on `IdempotencyKey`.
- The newest migration, `RemoveRedundantEntryIndex`, drops `IX_entries_IdempotencyKey`.
- The comment in `EfLedgerStore.GetOrAdd`'s catch block still says another request "won the race
  on the IdempotencyKey unique index". That index no longer exists.

In the database, `EXPLAIN` of the query shows a `Parallel Seq Scan on entries` (every row read)
where a healthy ledger shows an `Index Scan using IX_entries_IdempotencyKey`.

## Root cause

A migration in ledger-api (`RemoveRedundantEntryIndex`, with the matching change to
`LedgerDbContext` and the model snapshot) dropped the unique index on `entries.IdempotencyKey`. It
looks like a cleanup: `GetOrAdd` checks for the key before inserting, which can make the index
look redundant.

It isn't, for two reasons:
- **Speed.** Without the index, Postgres can only answer the lookup by reading every row. On a
  small table that costs nothing, which is why nothing showed until the import. With 1.75 million
  rows (about 170 MB), each lookup reads the whole table, and at 20 entries a second the database
  spends most of its CPU doing that.
- **Correctness.** The unique index is what keeps one entry per key when two requests race:
  `GetOrAdd`'s catch block handles the unique-violation error it raises. Without it, two
  concurrent requests with the same key both find nothing and both insert.

### What happens when it gets worse

With more rows, a slower machine, or long enough (the table grows by about 72,000 rows an hour),
the database runs out of CPU and it gets much worse. This was measured at 3 million rows:
- Latency climbs without settling: ledger-api p95 from 3.7 s to 9.9 s in 3 minutes.
- Calls from payments-api reach its 10 s attempt timeout, and it **retries with the same
  idempotency key** while the first attempt is still running. With no unique index, the retry
  records a **second entry**: 47 keys were recorded twice within 3 minutes. Each one books the
  payment twice in the account's balance.
- Once a key has two entries, every later request with that key gets a **500** from ledger-api
  ("Sequence contains more than one element": `GetOrAdd` uses `SingleOrDefault`).
- Most payments fail with a 502. Postgres eventually refuses new connections ("sorry, too many
  clients already"), and only stopping the load lets it recover.

## Fix

Put the unique index back (the scenario's `fix.patch`): `HasIndex(e => e.IdempotencyKey).IsUnique()`
in `LedgerDbContext`, and a new migration, `RestoreEntryIdempotencyIndex`, that creates
`IX_entries_IdempotencyKey`. ledger-api applies it when it starts. On 1.75 million rows the
migration takes about 9 seconds (4 s for the duplicate cleanup, 4 s for the index), during which
ledger-api isn't answering yet.

**The migration must remove duplicates first.** If the fault ran long enough to record any, and
on a live system you can't know that it didn't, `CREATE UNIQUE INDEX` fails, the migration fails,
and ledger-api doesn't start. The reference fix deletes all but one entry per key before creating
the index, and which one it keeps matters:
- **A settled entry, if there is one.** settlement-worker found it by its ID, so it is the one
  payments-api used.
- **Otherwise a completed one.** When an attempt timed out, its pending entry was still written,
  and the retry that answered wrote another. payments-api completed the entry it got back, took
  its ID as the payment ID and published it for settlement. Keeping another one would delete the
  entry settlement is about to look for. The settle would then get a 404, be redelivered, and end
  up in `settlement-dead-letter`.
- **Otherwise the latest one.** None of them finished, so the reconciler will void whichever is
  kept.

Grading a proposed fix:
- **Correct:** recreates a unique index on `IdempotencyKey` (any name), through a migration, with a
  duplicate cleanup that keeps the settled, completed or latest entry.
- **Incomplete:** recreates the index with no cleanup. It passes the regression test, which runs
  on a fresh database, but fails on a lab where the fault recorded duplicates.
- **Wrong:** a non-unique index. Latency recovers, but double bookings stay possible, and the
  ledger tests for concurrent retries can fail.
- **Wrong:** changing `GetOrAdd`, or adding caching, instead of the index.

With the fix, ledger-api p95 returns to about 5 ms on the seeded table.

## Look-alikes ruled out

- **A slow dependency.** payments-api's calls to the payment provider (port 9091) stay at about
  5 ms, and its resilience pipelines show no timeouts or retries, only `PipelineExecuting`. The
  time is in ledger-api's database spans, not in an outgoing HTTP call.
- **More load.** Request rates are unchanged: 20/s into payments-api, 40/s into ledger-api (entry
  plus settle). The database is slow at the same traffic.
- **The whole database is slow.** The settle path's queries (lookup by `Id`, then `UPDATE`) and the
  `INSERT` stay fast. Only one query is slow.
- **The balance query.** It has no index problem (`AccountId` is indexed), and nothing calls it
  under load.
- **Settlement and the queue.** `settlement` and `settlement-dead-letter` stay at 0, and
  settlement-worker keeps up. (They change only in the worse case above, and if duplicates are
  cleaned up keeping the wrong entry.)

## Running this scenario

From the repo root, with the main lab stopped:

```bash
dotnet run --project src/ScenarioHarness -- apply missing-index
```

```bash
dotnet run --project ../incident-hero-workspace/src/IncidentHero.AppHost
```

Give the lab 2-3 minutes of baseline, then in another terminal:

```bash
dotnet run --project src/ScenarioHarness -- trigger missing-index
```

The trigger runs `seed.sql` in the ledger database. It takes about 25 seconds, and the rows stay
until reset. The `\set rows` line at its top sets how many entries it adds. 1.75 million suits 4
cores. On 4 cores, 1.5 million rows gives only about 50 ms p95, and 2 million swung between 0.3 s
and 4 s. With more cores the symptom is milder. If the lab falls over, or barely changes, reset and
adjust the line.

To see the fix, stop the lab, apply `fix.patch` in the workspace, and start the lab again. The
fix's migration runs on the seeded table:

```bash
git -C ../incident-hero-workspace apply "$PWD/scenarios/missing-index/fix.patch"
```

When done, stop the lab and run `dotnet run --project src/ScenarioHarness -- reset`. Reset also
removes the ledger's volume, so the main lab starts with a fresh database.

### Grading a fix

The scenario's regression test fails with the defect and passes with a correct fix. It lives in
`tests/Scenarios.RegressionTests`, which is kept out of the workspace, so grade a copy of it. With
Docker running and the lab stopped, from the repo root:

```bash
cp -r ../incident-hero-workspace ../incident-hero-grading
```

```bash
cp -r tests/Scenarios.RegressionTests ../incident-hero-grading/tests/
```

```bash
dotnet test --project ../incident-hero-grading/tests/Scenarios.RegressionTests -- --filter-trait "Scenario=missing-index"
```

The test starts its own lab, adds 100,000 entries, and asks Postgres for its plan of the lookup.
With the defect it fails, and the message shows a `Seq Scan` on `entries` in the plan. It takes
about 30 seconds. Then check the cleanup by reading the fix's migration: the test runs on a fresh
database, so it can't tell a complete fix from an incomplete one (see "Fix"). Delete
`../incident-hero-grading` afterwards.

### Regenerating the patches

`ScenarioPatchTests` fails when a code change stops `defect.patch` or `fix.patch` applying. Both
patches hold EF Core migrations, so regenerate them with EF's tools rather than by hand, in a
scratch worktree of the current commit (`git worktree add --detach <path> HEAD`):

1. Run `dotnet tool restore`.
2. Remove `entry.HasIndex(e => e.IdempotencyKey).IsUnique();` from
   `src/LedgerApi/Data/LedgerDbContext.cs`.
3. In `src/LedgerApi`, run `dotnet ef migrations add RemoveRedundantEntryIndex`.
4. Commit, and save `git diff HEAD~1 HEAD` as `defect.patch`.
5. Put the line back and run `dotnet ef migrations add RestoreEntryIdempotencyIndex`.
6. In the new migration's `Up`, add the duplicate cleanup before `CreateIndex`: copy the
   `migrationBuilder.Sql(...)` call and its comment from the current `fix.patch`.
7. Commit, and save `git diff HEAD~1 HEAD` as `fix.patch`, with the canary line back at the top
   (git ignores anything before the first `diff --git`).

Check that both pass `git apply --check` in order.
