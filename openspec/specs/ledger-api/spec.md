# ledger-api Specification

## Purpose

Keeps the record of money moving into accounts and reports each account's balance, so other lab
services have one source of truth for balances.

## Requirements

### Requirement: Ledger records entries
ledger-api SHALL record an entry for an account ID, an amount in integer minor units and a currency
code, and return the new entry's ID.

#### Scenario: Entry recorded
- **WHEN** a client posts an entry for account `acc-1` of 1250 GBP minor units
- **THEN** ledger-api responds 201 with an entry ID

#### Scenario: Invalid entry
- **WHEN** a client posts an entry with a non-positive amount or no account ID
- **THEN** ledger-api responds 400 and records nothing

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

### Requirement: Entry lookups stay fast as the ledger grows
ledger-api SHALL find an existing entry by its idempotency key without reading every stored entry,
so recording an entry takes about the same time with millions of entries as with a few.

#### Scenario: Recording into a large ledger
- **WHEN** the ledger holds a million entries and a client posts a new entry
- **THEN** the database finds whether the key exists through an index, not by scanning the
  entries table

#### Scenario: Steady load on a large ledger
- **WHEN** the ledger holds 1.75 million entries and the lab runs under baseline load
- **THEN** ledger-api's p95 latency for recording an entry stays within a few times its latency
  on an empty ledger

### Requirement: Balance reflects recorded entries
ledger-api SHALL return an account's balance as the sum of its recorded entries, per currency.

#### Scenario: Balance after entries
- **WHEN** entries of 1250 and 750 GBP minor units are recorded for account `acc-1` and a client requests its balance
- **THEN** ledger-api returns a balance of 2000 GBP minor units for `acc-1`

#### Scenario: Unknown account
- **WHEN** a client requests the balance of an account with no entries
- **THEN** ledger-api responds 200 with a balance of zero and no currencies

### Requirement: Ledger entries persist
ledger-api SHALL store entries durably so they survive a restart of the lab.

#### Scenario: Balance after restart
- **WHEN** payments are posted and the AppHost is restarted
- **THEN** the account balance still includes those payments

### Requirement: Entries can be marked settled
ledger-api SHALL let a client mark the entry for a payment ID as settled, and report each entry's
settlement status. Marking an already settled entry SHALL succeed without changing it.

#### Scenario: Settle an entry
- **WHEN** a client marks the entry for payment `pay-1` as settled
- **THEN** the entry for `pay-1` is reported as settled

#### Scenario: Settle twice
- **WHEN** a client marks the entry for payment `pay-1` as settled a second time
- **THEN** ledger-api responds with success and the entry stays settled

#### Scenario: Unknown payment
- **WHEN** a client marks a payment ID with no ledger entry as settled
- **THEN** ledger-api responds 404
