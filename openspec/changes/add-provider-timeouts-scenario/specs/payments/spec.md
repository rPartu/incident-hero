# Spec Delta

## ADDED Requirements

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

## MODIFIED Requirements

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
