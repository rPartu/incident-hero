# Add baseline load

## Why
A diagnosis needs a "normal" to compare against, and faults only show under traffic.

## What Changes
- A `load-generator` project in the AppHost sending a steady, configurable rate of payments
  across a set of accounts.
- Rate and account count set by configuration, so scenarios can raise load later.

## Capabilities

### New Capabilities

- `load-generation`: steady, configurable payment traffic and a healthy baseline under it.

### Modified Capabilities

None.

## Impact

- New project: `LoadGenerator`, started by the AppHost.
- AppHost: rate and account count passed as environment variables; the generator is skipped in the
  `Testing` environment so `dotnet test` doesn't get the extra traffic.
- No new NuGet packages expected.

## Check
Run for 10 minutes with no fault: error rate under 1% and p95 under 500 ms on the Grafana dashboard.

## Headline
Foundation for scenario triggers and the healthy baseline in every recording.

## Out of scope
Fault triggers, alert rules.
