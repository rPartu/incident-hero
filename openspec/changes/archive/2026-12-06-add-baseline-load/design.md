# Design: Add baseline load

## Context
The lab only gets traffic when you send it by hand. See proposal.md for why a steady baseline matters.

## Goals / Non-Goals
- Goals: steady, configurable payment traffic and a measured healthy baseline.
- Non-Goals: fault triggers, traffic replay from production data.

## Decisions
- **A small C# load generator in the AppHost**: one language, started with the lab, and configurable through Aspire environment variables. Alternative: k6 or another load tool. Rejected because it's another language and runtime to learn for a few dozen lines of C#.
- **Fixed request rate (open model) with a `PeriodicTimer`.** Each tick starts a payment without awaiting it, so slowdowns show up in latency rather than quietly lowering throughput. Alternative: a closed loop that awaits each request. Rejected because it hides latency faults.
- **The generator's `HttpClient` has no resilience handler.** ServiceDefaults adds the standard handler to every client; it retries 5xx responses and opens a circuit breaker after repeated failures. Retries would inflate payments-api's request count above the target, and an open breaker would stop sending, which breaks "regardless of response times". The generator removes the handler and counts a failure as a failure. Alternative: keep it and tune it. Rejected because any retry or breaker setting still distorts the rate.
- **Every payment has a unique `Idempotency-Key`.** A repeated key is a replay (or a 409 with a different body), not new load.
- **Starts with the lab, except in `Testing`.** The baseline should always be present in recordings, so it starts automatically. `AppHostFixture` runs the whole AppHost under the `Testing` environment, where the generator is skipped so tests don't get 20 payments per second of extra traffic. Alternative: `WithExplicitStart()`. Rejected because a forgotten click means a recording without a baseline.
- **No custom metrics.** ServiceDefaults already records `http.client.request.duration` for the generator's HttpClient, and its count with `url_scheme="https"` is the achieved send rate. The filter matters: the generator's own OTLP export to the collector is also an HTTP client call (plain `http`, about 3 per second) and is counted too. Alternative: a dedicated achieved-rate metric. Rejected as a duplicate of one the framework already emits.
- **Accounts picked from a fixed set** so balances and queries look like real repeat traffic. Alternative: a new account per payment. Rejected because every balance would hold one entry.

## Under the hood
- **Open vs closed load**: a fixed request rate (open model) keeps pressure on even when the system
  slows, which is what makes latency faults visible; waiting for each response (closed model) hides them.
- **Why p95, not average**: averages hide the slow tail that users and alerts actually notice.
- **PeriodicTimer**: `await timer.WaitForNextTickAsync()` wakes on a fixed interval; it doesn't queue up
  missed ticks, which is fine because no tick waits for a response.
- **Configuration in Aspire**: `WithEnvironment` passes settings from the AppHost, so a scenario can
  change load without code changes.

## Risks / Trade-offs
- [Default load fills the ledger and Loki] → about 12,000 ledger rows and about 50,000 log lines per 10 minutes at 20 per second (HTTP logging plus business logs). Fine for a local lab; the README gives the volume-wipe command.
- [`PeriodicTimer` doesn't catch up on missed ticks, and Windows timers tick at about 15 ms] → fine at 20 per second (50 ms), but much higher rates would undershoot. The achieved-rate check below catches it.
- [A home-made generator can itself become the bottleneck] → its HttpClient request count shows the achieved rate; if that drops below target, the measurement is invalid.
