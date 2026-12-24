# Record payments as pending first, and reconcile the ones left pending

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
- **A ledger entry has a status: `Pending`, `Completed` or `Voided`.** The account balance counts
  only `Completed` entries. **BREAKING** for direct clients of ledger-api: a new entry starts as
  `Pending` and stays out of the balance until it is completed. payments-api is the only service
  that creates entries, so the change is contained to the flow below.
- **ledger-api can complete or void an entry**, by entry ID. Both are idempotent: repeating one
  succeeds without changing the entry, and an entry that is already in the other final state
  answers 409. It can also list entries that have been `Pending` for longer than a given age.
- **payments-api records the intent before it authorises.** The new order for one payment is:
  1. write a `Pending` entry to ledger-api, keyed by the client's Idempotency-Key;
  2. ask the provider to authorise it;
  3. complete the entry;
  4. publish PaymentAccepted and respond 201.

  If step 1 fails, nothing has been authorised and the client gets a 5xx, as today. If the
  provider refuses in step 2, payments-api voids the entry and responds 502. If step 3 fails, the
  client gets a 5xx and the entry stays `Pending` for reconciliation. A client retry with the same
  key reuses the pending entry, so it completes the payment instead of adding a second one.
- **payments-api reconciles old pending entries.** A background job in payments-api, on a fixed
  interval, takes entries that have been `Pending` longer than a cut-off (in configuration, tens
  of seconds), asks the provider for the authorisation's status by Idempotency-Key, and then:
  - completes the entry and publishes PaymentAccepted, if the provider authorised it;
  - voids the entry, if the provider has no authorisation for that key.

  It lives in payments-api because that service already owns the provider client and the
  PaymentAccepted publisher. Each run logs what it completed and voided, and the number of
  pending entries is exported as a metric, so a reconciler that falls behind shows in Grafana.
- **The stubbed provider answers a status lookup** by Idempotency-Key, so the reconciler has
  something to ask. Like the authorise stub, its answer can be changed at runtime through
  WireMock's admin API.

**For review: completing rather than voiding.** A payment left `Pending` was answered with a 5xx,
so the client was told it was not accepted. This proposal still completes it when the provider
authorised it, as a 5xx means "outcome unknown, retry with the same key" and the retry then gets
the same payment ID. The alternative is to void the authorisation at the provider and the entry,
so the books match what the client was told; that needs a void call to the stub and handling for a
void that fails. The rest of this change does not depend on the choice.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
- `ledger`: entries have a status; the balance counts only completed entries; entries can be
  completed, voided and listed by how long they have been pending.
- `payments`: a payment is recorded as pending before authorisation and completed after it; a
  refused authorisation voids the entry; pending entries are reconciled against the provider; the
  ledger-failure requirement says what happens to the pending entry.
- `scenario-harness`: the stubbed provider also answers an authorisation status lookup by
  Idempotency-Key.

## Impact
- **ledger-api:** a `Status` column on `entries` with an EF Core migration (existing rows become
  `Completed`), an index for the pending lookup, two new endpoints and one new query. The balance
  query gains a status filter.
- **payments-api:** the endpoint's order changes; `LedgerClient` gains complete, void and list
  calls; `ProviderClient` gains a status call; a new `BackgroundService` for reconciliation and
  one new metric. No new packages.
- **AppHost:** a second default mapping on the WireMock stub.
- **settlement-worker:** unchanged. It still settles only from PaymentAccepted, which is now
  published only for completed entries.
- **Scenarios:** the provider-timeouts and missing-index patches touch the files this change
  edits, so they are re-generated if they stop applying; `ScenarioPatchTests` catches that. The
  missing-index scenario (PR 12) adds an index to `entries`, so this change lands after it.
- **Tests:** integration tests for each step of the flow and for the reconciler, including a
  ledger that fails only on the complete call. Existing payment tests keep passing unchanged.

## Check
1. Start the lab. Post a payment: it responds 201 and its entry is `Completed`.
2. Leave an orphan on purpose: write a `Pending` entry straight to ledger-api, as if payments-api
   stopped after the provider authorised it, with the provider's status stub saying "authorised"
   for its key. Within one reconciliation interval the entry is `Completed`, the balance includes
   it, and settlement-worker settles it.
3. Write a second `Pending` entry for a key the provider does not know. It becomes `Voided` and
   never counts toward the balance.
4. In Grafana, the pending-entries metric rises with each orphan and falls back to zero, and
   payments-api's logs show each one being completed or voided.

## Headline
Protects the claim rather than moving it. The baseline lab gets rid of a consistency gap that an
agent could find and report instead of the planted fault, so a correct diagnosis is not
confused with a real bug that is always there. It also adds telemetry (pending count,
reconciliation logs) that later scenarios can use, such as reconciliation falling behind.

## Out of scope
- Voiding authorisations at the provider (see "For review" above), and authorisation expiry.
- Reconciling against provider reports or settlement files; only the per-key status lookup.
- Making payments fully asynchronous (accept with 202, authorise from a queue).
- A scenario built on this, such as a reconciler that falls behind or pending entries piling up.
- Alerts on the pending-entries metric.
- Changes to settlement-worker or to the settlement status of entries.
