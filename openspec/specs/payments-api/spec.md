# payments-api Specification

## Purpose

Accepts payment requests from clients and makes sure each accepted payment is recorded in the
ledger before the client is told it succeeded.

## Requirements

### Requirement: Payment accepted only after the ledger records it
payments-api SHALL respond with success to a valid payment only after ledger-api has recorded a
ledger entry for it. Amounts are integer minor units with a currency code.

#### Scenario: Valid payment
- **WHEN** a client posts a payment with an `Idempotency-Key` header, an account ID, a positive amount in minor units and a three-letter currency code
- **THEN** payments-api records an entry for that account and amount in ledger-api, using the client's key as the entry's idempotency key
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
payments-api SHALL respond with a server error when ledger-api cannot record the entry, so a client
never sees success for a payment the ledger does not have.

#### Scenario: Ledger unavailable
- **WHEN** a client posts a valid payment and ledger-api does not respond successfully, after any retries
- **THEN** payments-api responds with a 5xx status
- **AND** the response contains no payment ID

### Requirement: Payment authorised by the provider before the ledger records it
payments-api SHALL ask the payment provider to authorise each valid payment before recording it in
ledger-api, and SHALL record it only once the provider has authorised it.

#### Scenario: Provider authorises the payment
- **WHEN** a client posts a valid payment and the provider is healthy
- **THEN** payments-api gets the provider's authorisation, then records the entry in ledger-api
- **AND** responds 201 with the payment ID

#### Scenario: Provider fails
- **WHEN** a client posts a valid payment and the provider answers with a server error, after any retries
- **THEN** payments-api responds with a 5xx status and no payment ID
- **AND** no ledger entry is created and no PaymentAccepted event is published

### Requirement: A slow provider fails the payment fast
payments-api SHALL respond to a payment within 3 seconds when the provider is slow, and SHALL call
the provider at most 3 times for one payment, so retries cannot pile up on a struggling provider.

#### Scenario: Provider slower than the budget
- **WHEN** a client posts a valid payment and the provider takes 10 seconds to respond
- **THEN** payments-api responds with a 5xx status within 3 seconds
- **AND** the provider received at most 3 authorisation requests for that payment
- **AND** no ledger entry is created

### Requirement: Provider calls are visible in payments-api's telemetry
payments-api SHALL record each call attempt to the payment provider as a client span in the
payment's trace, and SHALL log each retry and timeout of those calls.

#### Scenario: Retried provider call
- **WHEN** the provider times out and payments-api retries the call twice
- **THEN** the payment's trace has 3 client spans to the provider
- **AND** payments-api has logged the retries and timeouts
