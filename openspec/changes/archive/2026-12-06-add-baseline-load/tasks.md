# Tasks

## 1. Load generator

- [x] 1.1 Add the `load-generator` worker project with ServiceDefaults: a `PeriodicTimer` loop that starts a payment per tick without awaiting it, with a unique `Idempotency-Key` each, over a fixed set of accounts, on an `HttpClient` with the standard resilience handler removed (no retries, no circuit breaker), and verify its HttpClient request rate in Grafana is about 20 per second
- [x] 1.2 Wire it into the AppHost (`WaitFor` payments-api) with rate and account count passed as environment variables, skipped in the `Testing` environment, and verify that changing the rate in the AppHost changes the request rate on the Grafana dashboard and that `dotnet test` starts no generator

## 2. Docs

- [x] 2.1 Update the README with the load settings and their defaults, the ledger growth at default load and the volume-wipe command, and verify the defaults match the AppHost

## 3. End-to-end check

- [x] 3.1 Run for 10 minutes at default load with no fault and verify error rate stays under 1% and p95 under 500 ms; save a dashboard screenshot for the phase 0 post
