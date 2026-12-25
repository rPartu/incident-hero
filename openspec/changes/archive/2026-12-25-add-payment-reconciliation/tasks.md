# Tasks

## 1. ledger-api: entry status and atomic moves

- [x] 1.1 Add the `EntryStatus` enum (`Pending`, `Completed`, `Voiding`, `Voided`) and a `Status`
  property on `LedgerEntry`, stored as text with `HasConversion<string>()`, with an index on
  `(Status, CreatedAtUtc)`. Run `dotnet ef migrations add AddEntryStatus` through the local tool
  and give the new column `defaultValue: "Completed"` in the migration, as the design's "Under the
  hood" describes. `POST /entries` still writes new entries as `Completed` in this task, so
  nothing else changes yet. Verify:
  - the migration's `Up` adds the column and the index, and its `Down` drops both;
  - started on an existing dev volume, the lab keeps every old entry's balance (old rows read as
    `Completed` in `psql`);
  - `dotnet build` has no warnings.
- [x] 1.2 Add `ILedgerStore.Move(entryId, from, to)` as one `ExecuteUpdateAsync` with
  `WHERE Id = @id AND Status = @from`, reading the entry only when no row changed: missing → not
  found, already at `to` → success, otherwise → conflict. Add `POST /entries/{id}/status`, allowing
  only `Pending → Completed`, `Pending → Voiding` and `Voiding → Voided` (any other move is 409).
  Add integration tests in `tests/IncidentHero.IntegrationTests` for the scenarios of "Entries move
  only along allowed status changes" and "Repeating a status change changes nothing" that start
  from a completed entry, plus the 404. Verify the tests pass and `dotnet build` has no warnings.
- [x] 1.3 Make `POST /entries` write new entries as `Pending`, filter `GetBalances` to `Completed`,
  and give `MarkSettled` the conditional form with `Status = Completed`, answering 409 for any
  other status. In payments-api, add `LedgerClient.MoveAsync` and complete the entry straight after
  recording it, keeping today's order otherwise, so payments still count in the balance. Add the
  remaining tests: the moves that start from `Pending`, including the race (20 completes and 20
  `Voiding` moves at once on one entry, exactly one success between them), and the scenarios of
  "Balance reflects recorded entries" and "Entries can be marked settled". Verify:
  - the new tests pass 5 runs in a row;
  - every existing test still passes. The one exception is `LedgerIdempotencyTests`, which posts
    straight to ledger-api and now completes its entry before checking the balance, as the
    MODIFIED "Repeated entries for one payment are recorded once" requirement says.

## 2. ledger-api: listing and reporting status

- [x] 2.1 Add `status` to the `POST /entries` and `GET /entries/{id}` responses, and add
  `GET /entries?status=<status>&olderThanSeconds=<n>` returning each entry's ID, idempotency key and
  status (400 for an unknown status or a negative age). Add tests for the "Entries can be listed by
  status and age" and "Entry status is reported" scenarios. The age test lists with
  `olderThanSeconds=0`, which includes a new entry, and `olderThanSeconds=3600`, which leaves it out,
  so it never sleeps. Verify the tests pass and `requests.http` has an example
  of each new call that runs against the lab.

## 3. The provider's void

- [x] 3.1 Add a second default mapping in `AppHost.cs`: `POST /void` answering 200, at the same low
  priority as `/authorize`. Add `ProviderClient.VoidAsync(idempotencyKey)`, sending the key in the
  `Idempotency-Key` header like `AuthorizeAsync`. Add an integration test that posts a
  higher-priority 500 mapping for `/void` through WireMock's admin API and checks that a void then
  fails, and succeeds again once the mapping is deleted. Verify:
  - the test passes;
  - the provider still sends no telemetry (the existing Loki test passes).

## 4. payments-api: pending first, then complete

- [x] 4.1 Reorder `POST /payments` as the design's "payments-api's flow" describes: write the
  pending entry, refuse with 409 ("payment was cancelled, use a new key") if the stored entry is
  `Voiding` or `Voided`, authorise, move to `Completed` (409 from the ledger → the same cancelled
  answer), then publish and answer 201. `LedgerClient.RecordEntryAsync` returns the stored
  status (added in group 2). Update the endpoint's comment. Add tests for the payments-api
  scenarios "Retry after an earlier attempt failed", "Ledger fails after authorisation" and "Retry
  after the void". For the ledger failing only on the complete call, the test adds a
  Postgres trigger that fails the move to `Completed` for its own key only (the integration tests
  reference `Npgsql`, as the regression tests already do). Verify:
  - every existing payment test passes, unchanged;
  - the new tests pass, and the provider-timeouts regression test still passes on main.

## 5. The reconciler

- [x] 5.1 Add `Reconciler : BackgroundService` in payments-api with `ReconciliationOptions`
  (`Interval`, default 10 s; `PendingCutoff`, default 90 s) bound from the `Reconciliation`
  section. Each run creates a scope, lists `Pending` and `Voiding` entries, claims the pending ones
  older than the cut-off (`Pending → Voiding`, skipping a 409), voids each `Voiding` entry at the
  provider, then moves it to `Voided`. A failed void or move leaves the entry for the next run, and
  an exception in one entry doesn't stop the run. Verify `dotnet build` has no warnings and the lab
  starts with the reconciler logging nothing at baseline load.
- [x] 5.2 Set `Reconciliation__Interval` to 1 s and `Reconciliation__PendingCutoff` to 10 s for the
  test lab, through the testing builder's environment for payments-api; 10 s stays above the
  provider's 3 s budget, so in-flight test payments aren't voided. Add tests for the scenarios of
  "Payments left pending are voided" and "A failed void is retried": an orphan written straight to
  ledger-api becomes `Voided` with a void received by the stub (checked through WireMock's request
  log), a recent pending entry is left alone, and a void failing once is retried. Verify the tests
  pass 5 runs in a row, and that the whole integration suite's run time grows by under 30 s.

## 6. Telemetry

- [x] 6.1 Add the `PaymentsApi.Reconciliation` meter with the
  `payments.reconciliation.unfinished_entries` gauge tagged `status`, register it with
  `WithMetrics(m => m.AddMeter(...))`, and log each void, skipped claim and failed void with the
  entry ID and idempotency key. Add a test for "An orphan is voided" in the telemetry tests: the
  gauge rises above zero in Prometheus, falls back to zero, and Loki has the void log line with the
  entry ID. Verify the test passes and the gauge shows on the Grafana Explore page.

## 7. Scenarios and gates

- [x] 7.1 Run `ScenarioPatchTests`. Regenerate any provider-timeouts or missing-index patch that no
  longer applies, keeping its defect and fix the same. Check that each scenario's answer key and
  regression test still describe the code. Verify:
  - `ScenarioPatchTests`, `WorkspaceLeakTests` and both scenario regression tests pass on main and
    fail on their workspaces as before;
  - `dotnet build` (no warnings), `dotnet format --verify-no-changes`, `dotnet test` and
    `openspec validate --all --strict` all pass.

## 8. Verification

- [x] 8.1 Run the proposal's check by hand on the dev lab, with the default 10 s interval and 90 s
  cut-off, and record the results in the change's `notes.md`:
  1. a payment answers 201 and its entry is `Completed`;
  2. a `Pending` entry written straight to ledger-api is `Voided` within about 100 s, the stub's
     request log has a void for its key, the balance never includes it and settlement-worker
     settles nothing for it;
  3. a payment posted with the orphan's key answers 409, asking for a new key;
  4. in Grafana, the unfinished-entries gauge rises with the orphan and returns to zero, and
     payments-api's logs show the void.

## Workflow follow-up

- Open the pull request once Roger has reviewed the tasks and the code.
- Archive the change with its specs synced after the pull request is approved.
