<!-- ANSWER-KEY-CANARY a1fb2a22-cc65-429c-9684-b1e84e442761 -->
# Answer key: payments failing while the payment provider is slow

This is the answer to the provider-timeouts scenario: what an investigator should find, the root
cause and the fix, and how to grade a proposed fix. It never goes into the workspace the
investigator gets (see the README's "Running a scenario"). The line at the top is a canary: if it
turns up anywhere an investigator can read, this file leaked.

The payment provider (a third party) is answering slowly, and payments-api waits far too long on
it. Most payments fail with a 502, and the ones that don't fail fast hang for 10 s or more.

The numbers below come from the lab at its baseline load of 20 payments a second, with the
provider taking 10 s per authorisation.

## Symptoms

On the **Incident Hero overview** dashboard (Grafana, <http://localhost:3000>). The panels use
5-minute rates, so give them 2-5 minutes to settle:

| Panel | Healthy | During the incident |
| --- | --- | --- |
| p95 latency, payments-api | about 20 ms | **10 s**, within a minute |
| Error rate, payments-api | 0 | **climbs to about 96%** over 5 minutes |
| Request rate, payments-api | 20/s | unchanged: the load keeps coming |
| p95 latency, ledger-api | about 5 ms | unchanged |
| Queue depth, `settlement` and `settlement-dead-letter` | 0 | unchanged |

10 s is the top bucket of the latency histogram, so p95 can't read higher. Payments actually hang
for 10, 20 and sometimes 30 s (see the trace below).

Most failures are fast, so the incident can look like a plain provider outage. Three things say
otherwise:
- **The slow tail:** about 5% of payments take 10 s or more. With healthy client settings, all of
  them would fail within 3 s.
- **The circuit breaker sawtooth:** the breaker opens, but about every 2 minutes it closes again,
  about 200 calls pile up on the provider at once, and they all time out.
- **Calls to the provider fall rather than rise:** from 20/s to about 0.05/s while the breaker is
  open, with bursts of up to 11/s when it closes.

## Where to look

### Metrics (Grafana Explore, Prometheus)

Polly's resilience events for the provider client, per minute. This is the clearest single signal:

```promql
sum by (event_name) (increase(resilience_polly_strategy_events_total{pipeline_name="ProviderClient-standard"}[1m]))
```

During the incident, `OnTimeout` and `OnRetry` come in bursts of 240-780 a minute, and
`OnCircuitOpened` (2-7 a minute) alternates with `OnCircuitClosed` (about one every 2 minutes).
When healthy, only `PipelineExecuting` shows.

Calls from payments-api to the provider (port 9091) per second, and how many are in flight:

```promql
sum(rate(http_client_request_duration_seconds_count{service_name="payments-api",server_port="9091"}[1m]))
```

```promql
sum(http_client_active_requests{service_name="payments-api",server_port="9091"})
```

Calls in flight sit at 1-2, then spike to about 200 each time the breaker closes.

### Logs (Grafana Explore, Loki)

The payments that failed:

```logql
{service_name="payments-api"} |= "Payment provider could not authorise payment"
```

Thousands of these, at error level. Most carry `BrokenCircuitException`, "The circuit is now open
and is not allowing calls": that says the breaker is open, not why.

Why, from Polly's own log of each attempt:

```logql
{service_name="payments-api"} |= "Execution attempt" |= "ProviderClient-standard" |= "timeout"
```

Each line reads "The operation didn't complete within the allowed timeout of '00:00:10'". **That
10 s is the root cause:** each attempt waits 10 s for the provider.

The provider itself logs nothing: like a real third party, it can only be seen from the client
side.

### A payment's trace (Grafana Explore, Tempo)

Find the slow payments with TraceQL:

```traceql
{resource.service.name="payments-api" && span.http.route="/payments" && duration > 9s}
```

Open one. Under `POST /payments` (which ends in a 502) are one or more `POST` client spans to port
9091, one after another, each lasting **10 s** and ending in `TaskCanceledException`: each one is an
attempt cut off by the attempt timeout. Then the breaker rejects the next retry and the payment
fails. A trace with 2 or 3 such spans held its payment for 20 or 30 s.

## Root cause

The provider client in payments-api (`src/PaymentsApi/Program.cs`, the `ProviderClient` resilience
settings) was changed to "give the slow provider more time":
- 10 s per attempt, instead of 1 s;
- 60 s in all, instead of 3 s;
- 5 retries, instead of 2;
- a 120 s circuit-breaker sampling window, to match the longer attempts.

With a healthy provider this changes nothing. When the provider slows down, each payment holds its
request open for up to 60 s and makes up to 6 calls. The circuit breaker limits the damage, but
each time it lets calls through again, each probe takes 10 s to fail, and a burst of payments piles
up behind it.

## Fix

Put back the provider budget (the scenario's `fix.patch`):

```csharp
options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(1);
options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(3);
options.Retry.MaxRetryAttempts = 2;
```

and remove the 120 s sampling window. Then restart payments-api.

The fix doesn't make payments succeed while the provider is slow: nothing on our side can. It makes
them fail within 3 s with at most 3 calls each. In the lab with the fix and the provider still
slow, p95 drops to about 5 ms, the error rate goes to 100%, the breaker stays open (each probe fails
after 1 s, so it never closes), and calls never pile up. Payments recover on their own once the
provider does.

## Look-alikes ruled out

- **The ledger:** ledger-api p95 stays at about 5 ms. payments-api records a pending entry before
  asking the provider, and completes it only once the provider has authorised it, so ledger-api
  sees less traffic, not slower traffic.
- **The reconciler:** every payment that fails at the provider leaves a pending entry. About 90 s
  later payments-api starts logging `Entry ... voided` for each of them, and the
  `payments_reconciliation_unfinished_entries` gauge climbs. That is the clean-up after the
  failures, not their cause: the voids follow the provider's timeouts, never precede them.
- **Settlement and the queue:** `settlement` and `settlement-dead-letter` stay at 0, and
  settlement-worker keeps up.
- **payments-api itself:** its request rate is unchanged, and the latency is all inside the client
  spans to the provider, not in its own code.

## Running this scenario

From the repo root, with the main lab stopped:

```bash
dotnet run --project src/ScenarioHarness -- apply provider-timeouts
```

```bash
dotnet run --project ../incident-hero-workspace/src/IncidentHero.AppHost
```

Give the lab 2-3 minutes of baseline, then in another terminal:

```bash
dotnet run --project src/ScenarioHarness -- trigger provider-timeouts
```

The trigger lasts until the lab restarts. To see the fix, stop the lab, apply `fix.patch` in the
workspace, start the lab and trigger again:

```bash
git -C ../incident-hero-workspace apply "$PWD/scenarios/provider-timeouts/fix.patch"
```

When done, stop the lab and run `dotnet run --project src/ScenarioHarness -- reset`.

### Grading a fix

The scenario's regression test fails with the defect and passes with a correct fix. It lives in
`tests/Scenarios.RegressionTests`, which is kept out of the workspace, so grade a copy of it. With
Docker running and the lab stopped, from the repo root:

```bash
cp -r ../incident-hero-workspace ../incident-hero-grading
```

```bash
cp -r tests/Scenarios.RegressionTests ../incident-hero-grading/tests/
```

```bash
dotnet test --project ../incident-hero-grading/tests/Scenarios.RegressionTests -- --filter-trait "Scenario=provider-timeouts"
```

Both tests pass with a correct fix. With the defect still there, both fail: the first because
payments-api doesn't answer within 10 s, the second because the payment's trace has more than 3
calls to the provider. It takes about 3 minutes, most of it the second test waiting for 3 calls
that never settle at 3. Delete `../incident-hero-grading` afterwards.

### Regenerating the patches

`ScenarioPatchTests` fails when a code change stops `defect.patch` or `fix.patch` applying. To
regenerate them, in a scratch worktree of the current commit: make the defect change in
`src/PaymentsApi/Program.cs` and commit it, save `git diff HEAD~1 HEAD` as `defect.patch`, then
restore the file from `HEAD~1`, commit, and save `git diff HEAD~1 HEAD` as `fix.patch`. Put the
canary line back at the top of `fix.patch` (git ignores anything before the first `diff --git`).
Check that both pass `git apply --check` in order, and that the worktree then matches the commit you
started from.
