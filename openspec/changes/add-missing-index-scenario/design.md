# Design

## Context
- ledger-api records an entry through `EfLedgerStore.GetOrAdd`. It first runs
  `SingleOrDefault(e => e.IdempotencyKey == key)`, then inserts. If the insert breaks the unique
  index on `IdempotencyKey`, it catches the `DbUpdateException` and returns the row that won the
  race. The unique index `IX_entries_IdempotencyKey` does two jobs: it makes the lookup fast, and
  it guarantees one row per key when two requests race.
- Migrations run when ledger-api starts in Development (`Database.MigrateAsync()`). Every lab run
  gets Development from launchSettings, tests included.
- The dev lab keeps Postgres data in the named volume `incident-hero-ledgerdb-data`. Labs started
  in the Testing environment, used by the integration and regression tests, use an anonymous
  volume instead. The workspace's AppHost is a copy of main's, so a lab started from the workspace
  uses the same named volume as the normal lab.
- payments-api calls the ledger through the standard resilience handler with its defaults (10 s
  per attempt, retries on timeouts and 5xx), and every retry carries the same idempotency key.
  The standard pipeline's 30 s total timeout bounds each call.
- The payment ID is the ledger entry ID. payments-api publishes the ID from the ledger response
  it received, and settlement-worker settles exactly that ID. A settle that gets a 404 is
  redelivered until RabbitMQ dead-letters it.
- With duplicates under one key, `GetOrAdd`'s `SingleOrDefault` throws "Sequence contains more
  than one element", so every later request with that key gets a 500. That is a second symptom
  of the defect, and payments-api's retries make it worse.
- The harness picks a trigger by the trigger file in the scenario folder. Each kind of trigger is
  an `ITrigger` registered in `AddScenarioHarness`, and `WireMockTrigger` is the only one so far.
  The harness runs external programs through `Git.Run`, which starts `git` only.
- No one calls `GET /accounts/{id}/balance` under load, so the `AccountId` index is not on the
  hot path. Only the idempotency-key index is.

## Goals / Non-Goals

**Goals:**
- A defect that is a believable schema change and lands on an existing lab database.
- A trigger the harness can run on Windows and Linux with only Docker, which the lab needs anyway.
- A regression test that is deterministic. It must not depend on timing.
- Leave no residue in the dev lab after `reset`.

**Non-Goals:**
- Making ledger-api fast at any scale. The bar is "lookups use an index", not a latency SLO.
- A general database admin tool in the harness. The trigger runs one SQL file against one
  database.
- Changing payments-api's ledger client. Its retries make the defect worse, and that is part of
  the scenario, not something to fix here.

## Decisions

### 1. The defect drops the unique index in a new migration
`defect.patch` adds a migration (`<timestamp>_RemoveRedundantEntryIndex`) that calls
`DropIndex("IX_entries_IdempotencyKey")`, with a `Down()` that recreates it. It also removes
`HasIndex(e => e.IdempotencyKey).IsUnique()` from `LedgerDbContext`, and the index from the model
snapshot. The patch is generated with `dotnet ef migrations add` in a workspace, so the migration,
designer file and snapshot are exactly what EF produces.

The name makes the change look like a cleanup. The story is that someone thought `GetOrAdd`'s
existence check made the index redundant, which is how missing indexes happen. The comment in
`GetOrAdd`'s catch block still mentions the unique index. The patch leaves it alone, as a real
cleanup would, so it is a clue for a reader of the code.

- *Alternative, editing `InitialCreate` instead:* rejected. A dev volume that already applied
  `InitialCreate` would never run the change, so the defect would not show on an existing lab.
- *Alternative, dropping the `AccountId` index:* rejected. Nothing calls the balance endpoint
  under load, so there would be no symptom.
- *Alternative, keeping the index and breaking the query, for example by comparing on `ToLower()`:*
  rejected. That is "the query can't use the index", a different category from "missing index".

### 2. The reference fix recreates the index after removing duplicates
`fix.patch` adds a migration (`<timestamp>_RestoreEntryIdempotencyIndex`) and puts `HasIndex(...)`
back in the model and snapshot. Before it creates the unique index, the migration runs one SQL
statement that deletes duplicate rows per `IdempotencyKey`. It keeps one row per key: a settled
row if there is one, otherwise the latest by `CreatedAtUtc` then `Id`.

Which row stays matters. When an attempt times out, its row is still written, and the retry that
answers writes a later one. payments-api uses the later row's ID as the payment ID and publishes
it to settlement. Keeping the earliest row would delete the one payments-api knows about: its
settle would get a 404, be redelivered, and be dead-lettered. That symptom looks like a poison
message. A settled row is certainly the one payments-api used. Among unsettled rows, the latest
is the retry that answered, because each attempt stamps `CreatedAtUtc` when it starts.

The delete is needed. While the defect runs, a slow ledger makes payments-api time out and
retry with the same key, and with no unique index a retry can record a second row. On a database
with even one duplicate, `CREATE UNIQUE INDEX` fails, the migration fails, and ledger-api won't
start. So a fix without the cleanup passes the regression test, on a fresh database, but fails the
live re-check. The answer key says so: it separates a minimal fix from an incomplete one.

- *Alternative, a non-unique index:* rejected. It fixes the latency but leaves double bookings
  possible, and it breaks the ledger spec's "recorded once" requirement under concurrency.
- *Alternative, creating the index `CONCURRENTLY`:* not needed for a lab. It also can't run
  inside EF's migration transaction without extra settings, which would add a second concept to
  the fix.

### 3. The trigger runs `seed.sql` with `psql` inside the lab's Postgres container
A new `PostgresTrigger : ITrigger` with `FileName => "seed.sql"`. It runs:

1. `docker ps --filter volume=<ledger volume> --format {{.Names}}` to find the dev lab's
   Postgres container. Aspire gives containers random suffixes, but only the dev lab mounts
   that named volume. Test labs use anonymous volumes and are never picked by mistake.
2. `docker exec -i <container> sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" exec psql -X -q -v
   ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d ledgerdb'`, with the SQL file on standard input.

Aspire sets up Postgres to ask for a password on local socket connections too, so `psql` needs
one. Aspire generates it, keeps it in the AppHost's user secrets, and passes it to the container
as `POSTGRES_PASSWORD`. The shell inside the container expands that variable, so the password
never reaches the harness or its output. (The first version of the plan assumed the image
trusts local connections; checking against the running lab showed it doesn't.) If no container matches, the trigger stops with the same "start the lab first" message
as the WireMock trigger. If `psql` exits non-zero, the trigger stops with `psql`'s error output.

`seed.sql` inserts 1.75 million rows with `generate_series`, then runs `ANALYZE entries`.
Keys look like `import-<n>`, account IDs `acc-<n mod 5000>`, amounts and currencies are plausible,
`CreatedAtUtc` is spread over the past year, and every row is settled. No value names the
scenario. The row count was tuned against baseline load until p95 showed the symptom clearly
without making the lab unusable. On a 4-core machine, 1.75 million rows gives a ledger p95 of 0.3
to 0.6 s. 2 million swung between 0.3 and 4 s from one run to the next, and 3 million exhausts
Postgres's CPU and then its connections (see notes.md).

To run `docker`, `Git.Run`'s process code becomes a small `ExternalCommand.Run(program,
workingDirectory, arguments, standardInput?)`, and `Git.Run` keeps its signature and calls it.

- *Alternative, connecting with Npgsql through the host port:* rejected. The port and password
  are assigned at random by Aspire, and the harness would need a new package.
- *Alternative, seeding through `POST /entries`:* rejected. Millions of HTTP calls is far too
  slow, and with the defect each one gets slower.
- *Alternative, a fixed Postgres port and password in the AppHost:* rejected. It changes the lab
  for every run to suit one trigger.

### 4. Reset removes the named volume, and refuses while a container uses it
`Workspace.Reset` first asks Docker whether any container, running or stopped, still uses
`incident-hero-ledgerdb-data`
(`docker ps -a --filter volume=... --format {{.Names}}`).

- If one does, reset stops and changes nothing. The message names the container(s) and says to
  stop the lab. A stopped container left behind by a killed AppHost also holds the volume, so the
  message also says `docker rm <name>` releases it.
- Otherwise reset removes the workspace, then runs `docker volume rm incident-hero-ledgerdb-data`.
  "No such volume" counts as success.
- If Docker can't be reached, no lab can be running, so reset removes the workspace and warns that
  the ledger data was not checked.

Aspire removes its containers when the AppHost stops, so a stopped lab leaves no container
holding the volume.

The volume name becomes a setting, `LabSettings(LedgerVolume)`, registered in
`AddScenarioHarness` and shared by the trigger and reset. `LabSettings.Default` uses
`incident-hero-ledgerdb-data`. Tests register their own setting with a random volume name, so a
test never touches the dev lab's real data, even when that lab is running on the same machine.
That also lets reset's volume handling be tested automatically: a test makes a throwaway volume
with `docker volume create` and checks reset removes it, and a volume that doesn't exist counts
as success. Only the "lab still running" case is checked by hand, because it needs a container.

A test reads `AppHost.cs` and fails if the name in `LabSettings.Default` differs, so a renamed
volume can't silently turn reset into a no-op.

- *Alternative, a separate volume for workspace labs:* rejected. The workspace's AppHost is a
  copy of main's, and changing it in the workspace would need its own patch on every scenario.

### 5. The regression test checks the query plan
`MissingIndexTests` in `tests/Scenarios.RegressionTests`, tagged
`[Trait("Scenario", "missing-index")]`, with its own `AppHostFixture`:

1. It posts one entry through ledger-api. That ensures migrations have run, and gives a real key
   to look up.
2. It opens an `NpgsqlConnection` with `App.GetConnectionStringAsync("ledgerdb")`, inserts
   100,000 rows with `generate_series`, and runs `ANALYZE entries`.
3. It runs `EXPLAIN (FORMAT JSON)` on the query EF sends for the lookup:
   `SELECT ... FROM entries WHERE "IdempotencyKey" = $1 LIMIT 2`.
4. It asserts that no plan node is a `Seq Scan` or `Parallel Seq Scan` on `entries`. The failure
   message includes the plan.

With the defect the planner has no choice but a scan, so the test fails every time. With the fix,
or on main, a unique-index lookup always wins at 100,000 rows. Nothing depends on timing.

The test project gets a reference to `Npgsql`. Its version is added to
`Directory.Packages.props` at 11.0.0, the version ledger-api already resolves. The test is
SQL-level on purpose: the ledger spec's scenario is "the database finds the key through an index".

- *Alternative, timing `POST /entries` on a big table:* rejected. It is slow to seed, depends on
  the machine, and is flaky in CI.
- *Alternative, checking `pg_indexes` for an index name:* rejected. A correct fix with a
  different index name would fail it.

### 6. "Recorded once" under concurrency is an ordinary integration test
The ledger spec's new "Retries that arrive together" scenario goes in
`tests/IncidentHero.IntegrationTests` (`LedgerTests` or a new `LedgerIdempotencyTests`). It sends
20 concurrent `POST /entries` with one key, and checks that every response carries one entry ID
and that the balance counts the amount once.

It is general ledger behaviour that holds on main, so it belongs with the lab's own tests, and it
is copied into the workspace like the rest of them. With the defect it may fail, since the race
is not certain to happen. That is evidence an on-call engineer would really have, not an answer
key. It is not the scenario's regression test, because it doesn't fail every time.

### 7. Runbook
`runbooks/slow-database.md`, in the same shape as `slow-dependency.md`. It covers:

- telling a slow query apart from a slow dependency (DB client spans vs HTTP client spans);
- the queries for `db_client_operation_duration_seconds`;
- Tempo searches on `span.db.system.name="postgresql"` sorted by duration;
- reading the statement text on the span, if Npgsql records it (checked in task 5.1);
- checking the schema the code expects (the migrations, the model) against the query's `WHERE`;
- a look-alike: a slow ledger caused by load from payments-api's retries.

It names no scenario, index or fix, and the leak test checks it like the other runbooks.

## Under the hood
- **EF Core migrations.** Each migration is a class with `Up`/`Down` methods that build SQL
  operations. Its designer file records the model at that point. `LedgerDbContextModelSnapshot`
  is the model after the newest migration, which is what `migrations add` diffs against.
  `MigrateAsync()` reads the `__EFMigrationsHistory` table and applies, in order, the migrations
  that table doesn't list. A migration that `main` doesn't know about stays listed in the
  history, which is one reason reset removes the volume.
- **B-tree indexes and the planner.** Without an index, Postgres can only answer
  `WHERE "IdempotencyKey" = $1` by reading every row: a sequential scan, which it may split
  across parallel workers. Its cost grows with the table. With a B-tree index, the lookup walks
  a few pages. The planner chooses from table statistics, which `ANALYZE` refreshes. Autovacuum
  would do it later on its own, but the seed and the test run it now so the plan is predictable.
  `EXPLAIN` shows the chosen plan without running the query.
- **Unique indexes and races.** Two transactions that check "does key exist?" at the same time
  both see "no". Only a unique index makes the second `INSERT` fail (SQLSTATE 23505), which EF
  turns into `DbUpdateException`. `GetOrAdd`'s catch depends on that error, so without the index
  the race silently records twice.
- **`docker exec` and the container's environment.** `docker exec` runs a process inside a
  running container, and `-i` connects the harness's standard input to it. The Postgres image
  sets up authentication on first start from `POSTGRES_HOST_AUTH_METHOD` and
  `POSTGRES_INITDB_ARGS`, which Aspire sets to require a password on every connection, local
  ones included. `docker exec` processes inherit the container's environment, so a shell started
  there can hand `$POSTGRES_PASSWORD` to `psql` through `PGPASSWORD`, which libpq reads.
- **Named volumes and Aspire.** `WithDataVolume("name")` mounts a Docker named volume, which
  outlives the container. Aspire's orchestrator (DCP) creates the containers when the AppHost
  starts and removes them when it stops. Docker refuses to remove a volume while any container,
  even a stopped one, refers to it.
- **Npgsql connection strings in Aspire tests.** `GetConnectionStringAsync("ledgerdb")` returns
  the string Aspire injects into ledger-api: the random host port and the generated password.

## Risks / Trade-offs
- [The symptom is too weak or too strong on another machine. The fault is CPU-bound, and on 4
  cores 1.75 million rows sits near the point where Postgres runs out of CPU.] → The answer key
  states the measured numbers and the machine, says they scale with core count, and says to
  change the `\set rows` line in `seed.sql` if a machine falls over or shows too little.
- [Seeding with the fix applied, so with the unique index, is slower] → That is fine. The
  trigger is meant to run on the defect. The answer key's re-check runs the fix's migration on a
  seeded table instead of seeding again.
- [Duplicates make the fix's migration fail on a live lab] → Decision 2 deletes them first, and
  the answer key explains why that step matters.
- [Reset now needs Docker and can refuse to run] → The message says exactly what to do. Docker
  being missing is treated as "no lab running", with a warning.
- [`docker ps --filter volume=` matching more than one container] → Only possible if two dev labs
  share the volume. The trigger then stops and lists the containers.
- [The DB spans may not carry the SQL text (`db.query.text`), which the answer key and runbook
  rely on] → Checked in task 5.1 while the lab is up. If it's missing, the evidence is the span
  name, which names the table and operation, together with the duration metric. The answer key
  and the runbook are written to match.
- [The fix's cleanup deletes a row someone depends on] → Decision 2 keeps the settled row, or the
  latest, which is the one payments-api returned and published.
- [The `GetOrAdd` comment is a strong clue] → Accepted. Real code has stale comments, and the
  scenario is not meant to be a trick.

## Migration Plan
None for users. After this change, `reset` also wipes the dev lab's ledger data. The README's
"Running a scenario" section says so.
