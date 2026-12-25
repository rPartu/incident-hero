# payments-api Specification

## Purpose

Accepts payment requests from clients and makes sure each accepted payment is recorded in the
ledger before the client is told it succeeded.

## Requirements

### Requirement: Payment accepted only after the ledger records it
payments-api SHALL respond with success to a valid payment only after ledger-api has recorded a
ledger entry for it and completed it. Amounts are integer minor units with a currency code.

#### Scenario: Valid payment
- **WHEN** a client posts a payment with an `Idempotency-Key` header, an account ID, a positive amount in minor units and a three-letter currency code
- **THEN** payments-api records an entry for that account and amount in ledger-api, using the client's key as the entry's idempotency key
- **AND** the entry is `Completed`
- **AND** responds 201 with the payment ID, which is the ledger entry ID

### Requirement: A retried payment is applied once
payments-api SHALL require an `Idempotency-Key` header on every payment and pass it to ledger-api
unchanged, so a client that resubmits a payment cannot have it applied twice.

#### Scenario: Retried payment
- **WHEN** a client posts the same payment with `Idempotency-Key: key-1` twice
- **THEN** both responses are 201 with the same payment ID
- **AND** the account balance includes the amount once

#### Scenario: Reused key with a different payment
- **WHEN** a client posts a payment with `Idempotency-Key: key-1`, then posts a different account, amount or currency with the same key
- **THEN** payments-api responds 409 with a problem description to the second request
- **AND** the account balance includes only the first payment

#### Scenario: Retry after an earlier attempt failed
- **WHEN** a payment with `Idempotency-Key: key-1` failed with a 5xx, its entry is still `Pending`, and the client posts it again with the same key
- **THEN** payments-api reuses the pending entry and responds 201 with its ID
- **AND** the account balance includes the amount once

### Requirement: Invalid payments are rejected
payments-api SHALL reject a payment with a missing `Idempotency-Key` header, a missing account ID,
a non-positive amount or a currency code that is not three letters, without calling the payment
provider or ledger-api.

#### Scenario: Non-positive amount
- **WHEN** a client posts a payment with an amount of 0
- **THEN** payments-api responds 400 with a problem description naming the invalid field
- **AND** no ledger entry is created
- **AND** the provider receives no authorisation request

#### Scenario: Missing idempotency key
- **WHEN** a client posts an otherwise valid payment without an `Idempotency-Key` header
- **THEN** payments-api responds 400 with a problem description naming the missing header
- **AND** no ledger entry is created
- **AND** the provider receives no authorisation request

### Requirement: Ledger failure is not reported as success
payments-api SHALL respond with a server error when ledger-api cannot record or complete the
entry, so a client never sees success for a payment the ledger does not count. An entry left
`Pending` by such a failure is voided later, as the reconciliation requirements describe.

#### Scenario: Ledger unavailable
- **WHEN** a client posts a valid payment and ledger-api does not respond successfully to the first write, after any retries
- **THEN** payments-api responds with a 5xx status
- **AND** the response contains no payment ID
- **AND** the provider receives no authorisation request

#### Scenario: Ledger fails after authorisation
- **WHEN** a client posts a valid payment, the provider authorises it, and ledger-api does not respond successfully when the entry is completed, after any retries
- **THEN** payments-api responds with a 5xx status and no payment ID
- **AND** the entry stays `Pending` and no PaymentAccepted event is published

### Requirement: Payment authorised by the provider before the ledger completes it
payments-api SHALL record each valid payment in ledger-api as `Pending` before asking the payment
provider to authorise it, and SHALL complete the entry only once the provider has authorised it.

#### Scenario: Provider authorises the payment
- **WHEN** a client posts a valid payment and the provider is healthy
- **THEN** payments-api records a pending entry, gets the provider's authorisation, then completes the entry
- **AND** responds 201 with the payment ID

#### Scenario: Provider fails
- **WHEN** a client posts a valid payment and the provider answers with a server error, after any retries
- **THEN** payments-api responds with a 5xx status and no payment ID
- **AND** the entry stays `Pending`, the balance does not include it and no PaymentAccepted event is published

### Requirement: A slow provider fails the payment fast
payments-api SHALL respond to a payment within 3 seconds when the provider is slow, and SHALL call
the provider at most 3 times for one payment, so retries cannot pile up on a struggling provider.

#### Scenario: Provider slower than the budget
- **WHEN** a client posts a valid payment and the provider takes 10 seconds to respond
- **THEN** payments-api responds with a 5xx status within 3 seconds
- **AND** the provider received at most 3 authorisation requests for that payment
- **AND** the account balance does not include the payment

### Requirement: Provider calls are visible in payments-api's telemetry
payments-api SHALL record each call attempt to the payment provider as a client span in the
payment's trace, and SHALL log each retry and timeout of those calls.

#### Scenario: Retried provider call
- **WHEN** the provider times out and payments-api retries the call twice
- **THEN** the payment's trace has 3 client spans to the provider
- **AND** payments-api has logged the retries and timeouts

### Requirement: Payments left pending are voided
payments-api SHALL, on a fixed interval, void every entry that has stayed `Pending` longer than a
configured cut-off: it marks the entry `Voiding`, asks the provider to void the authorisation for
the entry's idempotency key, then marks the entry `Voided`. A voided payment is never completed,
settled or counted in the balance.

#### Scenario: Authorised payment left pending
- **WHEN** the provider authorised a payment but its entry has stayed `Pending` longer than the cut-off
- **THEN** within one interval the provider receives a void for its idempotency key
- **AND** the entry is `Voided` and the account balance does not include it
- **AND** no PaymentAccepted event is published for it

#### Scenario: Payment the provider never authorised
- **WHEN** an entry has stayed `Pending` longer than the cut-off and the provider has no authorisation for its key
- **THEN** the provider's void succeeds and the entry is `Voided`

#### Scenario: Recent pending entry
- **WHEN** an entry has been `Pending` for less than the cut-off
- **THEN** the reconciler leaves it `Pending`

### Requirement: A failed void is retried
payments-api SHALL keep an entry `Voiding` when the provider's void fails, and SHALL try the void
again on each later interval until it succeeds.

#### Scenario: Provider void fails once
- **WHEN** the provider answers a void with a server error, then recovers
- **THEN** the entry stays `Voiding` after the first attempt
- **AND** is `Voided` after a later interval, with the provider having received the void again

### Requirement: A voided payment cannot be retried with its key
payments-api SHALL answer a payment whose idempotency key belongs to a `Voiding` or `Voided` entry
with 409 and a problem description saying the payment was cancelled and a new key is needed,
without calling the provider.

#### Scenario: Retry after the void
- **WHEN** the entry for `Idempotency-Key: key-1` is `Voided` and a client posts the payment again with that key
- **THEN** payments-api responds 409 with a problem description saying a new key is needed
- **AND** the provider receives no authorisation request

### Requirement: Reconciliation is visible in payments-api's telemetry
payments-api SHALL export the number of `Pending` and `Voiding` entries as a metric, and SHALL log
each entry it voids and each void that fails, with the entry ID and idempotency key.

#### Scenario: An orphan is voided
- **WHEN** an entry is left `Pending` and the reconciler voids it
- **THEN** the unfinished-entries metric rises above zero and then falls back to zero
- **AND** payments-api has logged the void with the entry ID
