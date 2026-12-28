# Notes: add-payment-reconciliation

## Manual check (task 8.1), 2026-12-24

Dev lab started with `dotnet run --project src/IncidentHero.AppHost`, default settings (10 s
interval, 90 s cut-off), in a Linux cloud container with Docker.

1. **Payment:** `POST /payments` with `Idempotency-Key: manual-pay-1` answered 201. Its entry read
   `{"status":"Completed","settled":true}` a few seconds later, and the account's balance was
   GBP 1250.
2. **Orphan:** `POST /entries` straight to ledger-api with key `orphan-1` answered
   `{"status":"Pending"}`. The entry then became `Voided`, and the provider stub's request log had
   exactly one `POST /void` for `orphan-1` and no `/authorize` for it. The account's balance stayed
   empty and the entry stayed unsettled. A second orphan (`orphan-2`), timed by polling every 2 s,
   was `Voided` after 93 s: the 90 s cut-off plus up to one 10 s interval.
3. **Retry with the orphan's key:** `POST /payments` with `Idempotency-Key: orphan-1` answered 409
   "Payment cancelled … Send it again with a new key."
4. **Grafana:** `max_over_time(payments_reconciliation_unfinished_entries{status="pending"}[10m])`
   was 1, and the gauge read 0 for both `pending` and `voiding` afterwards. Loki had
   `Entry 0ed15002-… voided: payment with idempotency key orphan-1 never finished` from payments-api.

## Gates

- `dotnet build` (no warnings), `dotnet format --verify-no-changes`, `openspec validate --all
  --strict` pass.
- `dotnet test`: 68 tests pass, twice in a row. The new ledger, recovery and reconciler tests
  passed 5 runs in a row on their own.
- Both scenarios' regression tests fail on their defect and pass with their fix, in scratch
  worktrees with the patches applied.

## Findings while implementing

- **The test lab needs a short metric export interval.** Aspire sets `OTEL_METRIC_EXPORT_INTERVAL`
  to 1 s only in Development; under the "Testing" environment it is the SDK's default 60 s, so a
  gauge value that lasts a few seconds can be missed. `AppHostFixture` sets it for payments-api.
- **A ledger failure on the complete call can outlast the test lab's 10 s cut-off.** The ledger
  client's standard resilience handler retries for up to about 30 s, so in the test lab the
  reconciler may claim the entry first, and the client then gets the 409 for a cancelled payment
  rather than the 5xx. Both are correct outcomes; the 90 s default avoids it in the lab.
- **The test lab's cut-off is 10 s, not the 5 s the tasks first planned.** In the full suite, with
  several labs sharing 4 cores, writing an entry, waiting 2 s and reading it back sometimes took
  over 5 s, so "a recent pending entry is left alone" was no longer about a recent entry. The test
  also skips itself, with the time it took, if its checks ever run past the cut-off.
- **`LedgerIdempotencyTests` changed.** It posts straight to ledger-api, so it now completes its
  entry before checking the balance, as the MODIFIED requirement says.
- **missing-index patches regenerated** with EF's tools, as the answer key describes. The fix's
  duplicate clean-up now keeps a completed entry before the latest one, and the answer key, the
  lookup query it quotes and the regression test's copy of that query include the new `Status`
  column.
- **provider-timeouts answer key:** a new look-alike, the reconciler's void logs and gauge, which
  follow the provider failures about 90 s later. The scenario's numbers were not re-measured.
- **The reconciler polls through a quiet client (added after main gained the diagnosis agent).**
  Its ledger client logs nothing per request and has no resilience handler. Otherwise, on an idle
  lab, its HttpClient and Polly log lines every 10 s fill the newest lines of payments-api's logs,
  and the agent's 10-line Loki queries (and `GrafanaLabTests`) stop seeing any payment.
- **The provider-void stub test was dropped in the merge with main,** which removed the tests of
  WireMock itself. A failing void is still exercised by `ReconcilerTests`.

