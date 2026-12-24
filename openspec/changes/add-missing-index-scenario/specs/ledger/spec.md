# Spec Delta

## ADDED Requirements

### Requirement: Entry lookups stay fast as the ledger grows
ledger-api SHALL find an existing entry by its idempotency key without reading every stored entry,
so recording an entry takes about the same time with millions of entries as with a few.

#### Scenario: Recording into a large ledger
- **WHEN** the ledger holds a million entries and a client posts a new entry
- **THEN** the database finds whether the key exists through an index, not by scanning the
  entries table

#### Scenario: Steady load on a large ledger
- **WHEN** the ledger holds a few million entries and the lab runs under baseline load
- **THEN** ledger-api's p95 latency for recording an entry stays within a few times its latency
  on an empty ledger

## MODIFIED Requirements

### Requirement: Repeated entries for one payment are recorded once
ledger-api SHALL require an idempotency key on every entry and record at most one entry per
idempotency key, so a retried request cannot apply a payment twice.

#### Scenario: Retried entry
- **WHEN** a client posts the same entry with idempotency key `pay-1` twice
- **THEN** both responses return the same entry ID
- **AND** the account balance includes the amount once

#### Scenario: Retries that arrive together
- **WHEN** several clients post the same entry with idempotency key `pay-1` at the same moment
- **THEN** every response returns the same entry ID
- **AND** the account balance includes the amount once

#### Scenario: Reused key with a different entry
- **WHEN** a client posts an entry with idempotency key `pay-1`, then posts a different account, amount or currency with the same key
- **THEN** ledger-api responds 409 to the second request
- **AND** the account balance includes only the first entry

#### Scenario: Missing idempotency key
- **WHEN** a client posts an entry without an idempotency key
- **THEN** ledger-api responds 400 and records nothing
