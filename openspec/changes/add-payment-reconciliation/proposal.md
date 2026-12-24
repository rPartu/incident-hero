# Record payments as pending first, and void the ones left pending

## Why
Today payments-api asks the provider to authorise a payment and only then writes it to the ledger.
If ledger-api fails between the two calls, or payments-api stops between them, the provider holds
an authorisation the ledger has no record of. Only a client retry with the same Idempotency-Key
repairs it; if the client never retries, the lab's own records and the provider's disagree, and
nothing notices. This gap was found in the review of PR 11, and the chosen fix was this one:
record the intent first, then reconcile.

It should be fixed in the baseline, not left in place. The scenario-harness spec requires that
`main` has no planted defects, and none of the planned scenarios needs this gap. A diagnosis is
only trustworthy if the lab it runs on is healthy apart from the fault under test.

## What Changes
- **A ledger entry has a status: `Pending`, `Completed`, `Voiding` or `Voided`.** The account
  balance counts only `Completed` entries. **BREAKING** for direct clients of ledger-api: a new
  entry starts as `Pending` and stays out of the balance until it is completed. payments-api is
  the only service that creates entries, so the change is contained to the flow below.
- **ledger-api moves an entry between statuses**, by entry ID, and only along
  `Pending -> Completed` or `Pending -> Voiding -> Voided`. Each move is atomic, so a completion and
  a void can't both win. Repeating a move succeeds without changing the entry; a move the entry's
  status doesn't allow answers 409. It can also list entries that have been `Pending` for longer
  than a given age, and every `Voiding` entry.
- **payments-api records the intent before it authorises.** The new order for one payment is:
  1. write a `Pending` entry to ledger-api, keyed by the client's Idempotency-Key;
  2. ask the provider to authorise it;
  3. complete the entry;
  4. publish PaymentAccepted and respond 201.

  If step 1 fails, nothing has been authorised and the client gets a 5xx, as today. If step 2 or 3
  fails, the client gets a 5xx and the entry stays `Pending`. payments-api doesn't try to undo
  anything itself, because a provider timeout leaves it unknown whether the payment was
  authorised; the reconciler handles every case the same way. A client retry with the same key
  while the entry is still `Pending` reuses it and can complete the payment. Once the entry is
  `Voiding` or `Voided`, a retry with that key answers 409, saying the payment was cancelled and a
  new key is needed.
- **payments-api compensates old pending entries.** The payment is a small saga: when it can't
  finish, the reconciler undoes the step that may have happened, so the books match the 5xx the
  client was told. A background job in payments-api, on a fixed interval:
  1. takes entries that have been `Pending` longer than a cut-off (in configuration, tens of
     seconds) and marks each one `Voiding`, which stops any later retry from completing it;
  2. asks the provider to void the authorisation for that Idempotency-Key, which succeeds whether
     or not one exists;
  3. marks the entry `Voided`.

  If the void call fails, the entry stays `Voiding` and the next run tries again. The job lives in
  payments-api because that service already owns the provider client. Each run logs what it
  voided, and the number of `Pending` and `Voiding` entries is exported as a metric, so a
  reconciler that falls behind shows in Grafana.
- **The stubbed provider accepts a void** by Idempotency-Key. Like the authorise stub, its answer
  can be changed at runtime through WireMock's admin API, so a failing void can be tried.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
- `ledger`: entries have a status; the balance counts only completed entries; entries move only
  along the allowed status changes, and can be listed by status and age.
- `payments`: a payment is recorded as pending before authorisation and completed after it;
  pending entries left by a failure are voided at the provider and in the ledger; a retry of a
  voided payment is refused; the ledger-failure requirement says what happens to the pending entry.
- `scenario-harness`: the stubbed provider also accepts a void by Idempotency-Key.

If PR 14 (the spec renames) merges first, these become `ledger-api`, `payments-api` and
`scenario-harness/payment-provider`.

## Impact
- **ledger-api:** a `Status` column on `entries` with an EF Core migration (existing rows become
  `Completed`), an index for the pending lookup, status-change endpoints and one new query. The balance
  query gains a status filter.
- **payments-api:** the endpoint's order changes; `LedgerClient` gains the status-change and list
  calls; `ProviderClient` gains a void call; a new `BackgroundService` for reconciliation and
  one new metric. No new packages.
- **AppHost:** a second default mapping on the WireMock stub.
- **settlement-worker:** unchanged. It still settles only from PaymentAccepted, which is
  published only for completed entries, so a voided payment is never settled.
- **Scenarios:** the provider-timeouts and missing-index patches touch the files this change
  edits, so they are re-generated if they stop applying; `ScenarioPatchTests` catches that. The
  missing-index scenario (PR 12) adds an index to `entries`, so this change lands after it.
- **Tests:** integration tests for each step of the flow and for the reconciler, including a
  ledger that fails only on the complete call, a void that fails once, and a retry racing the
  reconciler. Existing payment tests keep passing unchanged.

## Check
1. Start the lab. Post a payment: it responds 201 and its entry is `Completed`.
2. Leave an orphan on purpose: write a `Pending` entry straight to ledger-api, as if payments-api
   stopped after the provider authorised it. Within one reconciliation interval the entry is
   `Voided`, the provider stub has received a void for its key, the balance never includes it,
   and settlement-worker settles nothing for it.
3. Post a payment with the orphan's key: payments-api answers 409, saying a new key is needed.
4. In Grafana, the pending-entries metric rises with the orphan and falls back to zero, and
   payments-api's logs show it being voided.

## Headline
Protects the claim rather than moving it. The baseline lab gets rid of a consistency gap that an
agent could find and report instead of the planted fault, so a correct diagnosis is not
confused with a real bug that is always there. It also adds telemetry (pending count,
void logs) that later scenarios can use, such as reconciliation falling behind.

## Out of scope
- Completing an orphaned authorisation instead of voiding it.
- Authorisation expiry at the provider, and reconciling against provider reports or settlement
  files.
- Making payments fully asynchronous (accept with 202, authorise from a queue).
- A scenario built on this, such as a reconciler that falls behind or pending entries piling up.
- Alerts on the pending-entries metric.
- Changes to settlement-worker or to the settlement status of entries.
