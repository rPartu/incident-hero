# Design: Record payments as pending first, and void the ones left pending

## Context
payments-api authorises at the provider, then writes one ledger entry with `POST /entries`, then
publishes PaymentAccepted. ledger-api stores entries in one Postgres table, `entries`, through EF
Core, with a unique index on `IdempotencyKey`. An entry has no status today: it exists or not, and
`SettledAtUtc` records settlement. See proposal.md for why the order has to change, and the specs
for the required behaviour.

Constraints that shape the design:
- One instance of each service runs in the lab, so there is no need for leader election or
  distributed locks.
- The provider is a WireMock stub. It keeps no state, so it can't remember which keys it
  authorised; it can only answer each request by its mappings.
- The ledger client uses the ServiceDefaults resilience handler, whose total timeout is 30 s. One
  payment can therefore take up to about 3 s (provider) plus 2 × 30 s (two ledger calls).

## Goals / Non-Goals
- Goals: no path where the provider holds an authorisation that the ledger counts nowhere and
  nothing will clean up; a race between a client retry and the reconciler can't produce a
  completed entry with a voided authorisation.
- Non-Goals: exactly-once void calls (the provider's void is idempotent, so at-least-once is
  enough); voiding in the request path; more than one reconciler instance.

## Decisions

### A status column on `entries`, not a second table
`Status` is a C# enum (`Pending`, `Completed`, `Voiding`, `Voided`) stored as text through EF
Core's `HasConversion<string>()`, so rows read clearly in `psql` and in traced SQL. One table keeps
the balance a single filtered `SUM`. A separate "payment intents" table would show the saga more
explicitly, but it would need a join or a copy step for every payment, and the ledger would hold
two records of one payment.

### Moves are one conditional `UPDATE`
A move is `UPDATE entries SET status = @to WHERE id = @id AND status = @from`, written with EF
Core's `ExecuteUpdateAsync`. If it updates one row, the move happened. If it updates none, the
store reads the entry: missing is 404, already at `@to` is success (the idempotent repeat), and
anything else is 409. Postgres takes a row lock for the `UPDATE`, so when a retry's completion and
the reconciler's claim race, exactly one of them matches `status = 'Pending'`.

The simpler-looking alternative is to load the entity, check its status and `SaveChanges`, as
`MarkSettled` does. That reads and writes in two steps, so two callers can both see `Pending`
and both write. Fixing it needs a concurrency token or a transaction with a lock; the conditional
update is shorter than either.

`MarkSettled` gains `AND status = 'Completed'` in the same way.

### One status endpoint on ledger-api
- `POST /entries` keeps its shape and adds the stored entry's `status` to the response, so
  payments-api can tell a fresh entry, a pending one to reuse and a voided one to refuse.
- `POST /entries/{id}/status` with `{ "status": "Completed" }` (or `Voiding`, `Voided`) does a move.
  One endpoint keeps the allowed moves in one place, `Pending → Completed`,
  `Pending → Voiding` and `Voiding → Voided`, instead of three endpoints with one rule each.
- `GET /entries?status=Pending&olderThanSeconds=90` lists entries for the reconciler.
- `GET /entries/{id}` adds `status` next to `settled`.

### payments-api's flow
1. `POST /entries`. The ledger answers 409 for a key used by a different payment, as today. If the
   stored entry is `Voiding` or `Voided`, payments-api answers 409, saying the payment was
   cancelled and a new key is needed.
2. Authorise at the provider. On failure, answer 502 and leave the entry `Pending`.
3. Move to `Completed`. On failure, answer 502. On 409, which means the reconciler has claimed the
   entry, answer 409 as in step 1.
4. Publish PaymentAccepted and answer 201.

A retry of a payment that is already `Completed` goes through steps 2 and 3 again. The provider
deduplicates by key and the move is idempotent, so the retry answers 201 with the same ID without
a special case. payments-api never voids in the request path: after a provider timeout it can't
tell whether the payment was authorised, and the reconciler already covers every case.

### The reconciler is a `BackgroundService` in payments-api
It runs every `Reconciliation:Interval` (default 10 s) on a `PeriodicTimer`. Each run:
1. lists `Voiding` entries and `Pending` entries older than `Reconciliation:PendingCutoff`
   (default 90 s);
2. for each pending one, moves it to `Voiding`. A 409 means a retry completed it first, so it is
   skipped;
3. for each `Voiding` entry, calls the provider's void, then moves the entry to `Voided`. If the
   void fails, the entry stays `Voiding` for the next run.

The cut-off is 90 s rather than "tens of seconds" because a request can take up to about 63 s,
and 90 s leaves a margin above that
(see Context). A shorter cut-off would still be safe, because the claim makes the request's own
completion fail with 409, but it would cancel payments that were about to succeed.

It lives in payments-api because that service already has the provider client and the ledger
client. A separate worker project would need both again, plus its own AppHost entry, for no
behaviour that this one lacks. settlement-worker is the wrong home: it reacts to events and doesn't
talk to the provider.

### The provider's void mirrors authorise
`POST /void` with the same `Idempotency-Key` header as `POST /authorize`. The AppHost adds a second
low-priority default mapping answering 200. A trigger can add a higher-priority 500 mapping
through WireMock's admin API to test a failing void, in the same way the authorise errors work
today. `ProviderClient.VoidAsync` uses the provider client's existing resilience settings.

### Telemetry
A `Meter` named `PaymentsApi.Reconciliation` with one `ObservableGauge<long>`,
`payments.reconciliation.unfinished_entries`, tagged `status=pending|voiding`. Each run stores the
counts it listed, and the gauge reports them. payments-api registers the meter with
`WithMetrics(m => m.AddMeter(...))`, so it is exported with the rest. Each void, each skipped claim
and each failed void is logged with the entry ID and idempotency key.

To count all pending entries, the gauge needs the list with age 0. The reconciler fetches that and
filters by age itself, so one call serves both.

## Under the hood
- **`ExecuteUpdateAsync`** (EF Core 7+) turns a LINQ `Where` plus `SetProperty` into one SQL
  `UPDATE` sent straight to the database. It skips the change tracker, so nothing is loaded and
  the row count it returns is what tells the store whether the move happened.
- **Row locks in Postgres:** an `UPDATE` locks each row it changes until the transaction ends. A
  second `UPDATE ... WHERE status = 'Pending'` on the same row waits, then re-checks the condition
  against the committed row, finds `Completed` or `Voiding`, and updates nothing. This is why the
  conditional update is atomic without an explicit transaction.
- **Value converters:** `HasConversion<string>()` makes EF write the enum's name and parse it on
  read; LINQ comparisons on the enum are translated to text comparisons in SQL.
- **The migration:** `dotnet ef migrations add AddEntryStatus` generates an `AddColumn` call. Giving
  it `defaultValue: "Completed"` fills existing rows, because every entry written before this
  change was a finished payment. New rows always set the status in code. The migration also adds
  an index on `(Status, CreatedAtUtc)` for the reconciler's query.
- **`BackgroundService`:** the host calls `ExecuteAsync` once at startup and cancels its token at
  shutdown. `PeriodicTimer.WaitForNextTickAsync` waits for the next tick without overlapping runs:
  if a run is slow, the next tick waits for it.
- **Typed clients in a singleton:** `LedgerClient` and `ProviderClient` are registered as transient
  by `AddHttpClient<T>`. Injecting one straight into the singleton background service would keep
  one `HttpClient` and its handler for the life of the process, so DNS and handler rotation would
  stop. The reconciler creates a scope per run with `IServiceScopeFactory` and resolves the clients
  from it.
- **`ObservableGauge`:** the OpenTelemetry SDK calls the gauge's callback at each export (every
  few seconds), instead of the code pushing values. The callback reads the counts from the last run.
- **WireMock priorities:** a lower number wins. Default stubs use priority 100, so any mapping a
  trigger posts with the default priority overrides them, and deleting it brings the default back.

## Risks / Trade-offs
- [The reconciler voids a payment the client still hopes will succeed] → the 90 s cut-off is beyond
  the longest request; a client retrying after that gets a clear 409 asking for a new key.
- [The reconciler stops, and pending entries pile up] → the gauge shows it in Grafana. Alerts are
  out of scope.
- [A void reaches the provider but the move to `Voided` fails] → the entry stays `Voiding` and the
  void is sent again. The provider's void is idempotent, so the repeat is harmless.
- [Load creates pending entries faster than one reconciler run clears them] → only orphans are
  listed, so in normal operation each run sees close to nothing. The run handles entries one by
  one; batching can wait until the metric shows a need.
- [The payments-api spec reaches 11 requirements, past the ~10 at which config.yaml says to split
  it] → split it into areas, as scenario-harness was, in a change of its own after this one.
- [Scenario patches stop applying] → `ScenarioPatchTests` fails; the provider-timeouts and
  missing-index patches are regenerated against the new code.

## Migration Plan
- The specs already use the project paths from the spec renaming (PR 14), and the migration
  sits after the missing-index scenario's (PR 12), both merged.
- The EF migration runs at ledger-api startup in development, as today. Existing rows become
  `Completed`, so balances don't change.
- Rollback: revert the change. The migration's `Down` drops the column and its index.

## Open Questions
- The exact interval and cut-off values. Both are in configuration and can be tuned from what the
  lab shows under baseline load, with no change to the specs.
