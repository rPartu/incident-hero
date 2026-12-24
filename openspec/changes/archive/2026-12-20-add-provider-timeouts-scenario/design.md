# Design: Add the scenario harness and the provider-timeouts scenario

## Context
payments-api calls ledger-api through a typed `HttpClient`. ServiceDefaults gives every client the
standard resilience handler (`ConfigureHttpClientDefaults`), with its default settings: a 10 s
timeout per attempt, a 30 s total, 3 retries and a circuit breaker. Nothing in the lab is a third
party, and nothing can plant a fault. See proposal.md for why, and the two delta specs (`scenario-harness`,
`payments`) for the required behaviour.

The scenario's value depends on one thing: **with the fault active, the telemetry must point at
the cause.** An agent (or a person following the runbook) must be able to get from "payments are
slow" to "payments-api's provider client waits too long and retries too much", using only what
Grafana shows. Most decisions below serve that.

## Goals / Non-Goals

**Goals:**
- A fault that looks like a real provider incident, and that the telemetry pins on one component
  (payments-api) and one cause (its provider client's timeout and retry settings).
- A harness small enough to read in one sitting, built the same way for the next two scenarios.

**Non-Goals:**
- A generic scenario format or plugin system. Three scenarios don't justify one.
- Starting or stopping the lab from the harness. You start the AppHost yourself, as you do now.

## Decisions

### Provider: a WireMock.Net container from `WireMock.Net.Aspire`
`builder.AddWireMock("payment-provider", port: 9091)` in the AppHost, with
`.WithImageTag("2.36.0")` so the image can't change under the scenario. The image's default tag is
`latest`. A C# mapping posted at startup (`WithApiMappingBuilder`) answers `POST /authorize` with
200 and a small JSON body. payments-api gets `.WithReference(provider)`, so
`https+http://payment-provider` resolves through service discovery like ledger-api does. A container
starts with no state, which meets the "provider starts healthy" requirement for free.

The fixed host port (9091) is there for the harness. Aspire assigns other ports at random, and the
trigger needs a known address for WireMock's admin API (`/__admin`). Grafana already uses a fixed
port for the same reason. `DistributedApplicationTestingBuilder` still randomises ports in tests, so
the test classes running in parallel don't clash.

Alternatives: our own ASP.NET service (more code, and it would send telemetry a real provider
doesn't), and the Java `wiremock/wiremock` image (bigger, and its stubs are JSON). See the proposal.

### payments-api: a `ProviderClient` with its own resilience settings
A typed `ProviderClient`, built like `LedgerClient`, with one method: `AuthorizeAsync`. The payment
endpoint calls it before `RecordEntryAsync`. A provider failure is handled the same way as a ledger
failure, with its own log line and problem title:
- `HttpRequestException`, or Polly's `ExecutionRejectedException` (a timeout or an open circuit),
  gives a 502 titled "Payment provider unavailable".
- It also logs an error naming the provider: `Payment provider could not authorise payment for
  account {AccountId}`.

The client's resilience settings get their own block in `Program.cs`. It removes the handler
ServiceDefaults gave the client, then adds the client's own:
`.RemoveAllResilienceHandlers().AddStandardResilienceHandler(options => ...)`.
- the attempt timeout is 1 s;
- the total timeout is 3 s;
- there are 2 retries, 100 ms apart, so at most 3 calls per payment.

That gives the specs' budget. Task 2.1 checked how to get there with a throwaway client against a
server that never answers in time:
- **Named options don't work here.** The handler ServiceDefaults adds through
  `ConfigureHttpClientDefaults` reads the options named `"-standard"`, shared by every client.
  Options named `"ProviderClient-standard"` are never read, and the client keeps the defaults:
  30 s and up to 4 calls.
- **Adding a second handler doesn't work either.** It would stack two pipelines, so two sets of
  retries would multiply.
- **Removing the shared handler, then adding the client's own, works.** The probe saw one
  pipeline reading `"ProviderClient-standard"`: 3 calls, and a timeout at 3.0 s, every run.
  `RemoveAllResilienceHandlers` is marked experimental (`EXTEXP0001`), so `Program.cs` opts in
  with a `#pragma` and a comment saying why.
- **The retry delay has to be short.** With the default backoff (about 2 s, growing), only one
  call fits in 3 s and the retries never happen. At 100 ms, 3 attempts fit, which is what makes
  "at most 3 calls" and the spec's "3 client spans" real.

Alternative: put the numbers in `appsettings.json`. Rejected for now. In code, the defect and the
fix are a diff the agent can read, review and keep small, and the numbers can't drift apart in
three appsettings files.

### The defect: "give the slow provider more time"
The defect patch changes that settings block the way a well-meaning engineer might after a
provider blip, with a comment saying so:
- the attempt timeout goes up to 10 s;
- the total timeout goes up to 60 s;
- retries go up to 5.

The breaker's sampling duration is raised to 120 s with them, because the options validation
requires it to be at least twice the attempt timeout. Nothing else in the patch looks wrong. The
code builds, all other tests pass, and with a healthy provider nothing changes. The bug only shows
when the provider slows down. That is what makes it a realistic incident rather than a planted typo.

Under the trigger (each provider call takes 10 s) at baseline load (20 payments/s), measured in
the lab (task 4.4, recorded in `notes.md`):
- In the first minute, each payment holds its request open for 10 s or more and the calls time out:
  over 700 Polly timeouts a minute.
- The circuit breaker opens within that first minute. While it is open, payments fail in under
  5 ms with a 502 and almost no calls reach the provider (about 0.05 a second, against 20 at the
  baseline).
- About every 2 minutes the breaker closes again. About 200 calls then pile up on the provider for
  10 s each, all time out, and it opens again. That sawtooth is what tells the defect apart: with
  the fix, the breaker also opens, but each probe fails after 1 s, so it never closes, calls never
  pile up, and every payment fails fast.
- Overall, about 96% of payments fail and about 5% take 10 s or more, so payments-api's p95 reads
  10 s, against 21 ms at the baseline. With the fix it reads 5 ms.

The provider call rate falls, rather than climbing to the "6 calls per payment" the retry count
allows, because the breaker cuts the calls off. That was an expectation of an earlier version of
this design, which the lab disproved. The defect was kept as one changed setting group, rather
than also loosening the breaker to make a retry storm show: a breaker that hides the problem is
realistic, and seeing through it is worth the agent learning.

The fix doesn't make payments succeed while the provider is slow: nothing on the payments side
can. It bounds the damage: payments fail within 3 s, and calls never pile up on the provider.

The reference fix restores the 1 s / 3 s / 2-retry block and removes the comment. Alternatives:
- **Deleting the settings block, so the defaults apply (10 s / 30 s / 3 retries).** Rejected.
  The bug becomes "something is missing", which is harder to see in a diff, and the defaults
  aren't obviously wrong.
- **Breaking the call itself, for example with no cancellation.** Rejected. That isn't a
  configuration mistake, which is the category this scenario stands for.

### The evidence the fault leaves
This is what the agent and the runbook have to work from. It is listed here so the
implementation is checked against it:
- **Metrics:**
  - payments-api's `http.server.request.duration` p95 jumps from about 20 ms to 10 s. The default
    histogram's top bucket is 10 s, so p95 can't read higher, whatever the real wait.
  - payments-api's 5xx rate climbs to about 96% over 5 minutes.
  - Client-side `http.client.request.duration` to the provider (`server_port="9091"`) shows the
    call rate falling well below the baseline, in bursts.
  - `http.client.active_requests` to the provider spikes to about 200 each time the breaker
    closes.
- **Polly metrics:** `resilience.polly.strategy.events`, with the event names (`OnRetry`,
  `OnTimeout`, `OnCircuitOpened`) as tags. This needs `AddMeter("Polly")` in ServiceDefaults. It's
  one line, and it's the clearest single signal: bursts of `OnTimeout` and `OnRetry`, with
  `OnCircuitOpened` and `OnCircuitClosed` alternating. Task 2.1 confirmed the
  meter (`Polly`) and its instruments (`resilience.polly.strategy.events`,
  `resilience.polly.strategy.attempt.duration`, `resilience.polly.pipeline.duration`). Prometheus
  adds `_total` to the counter.
- **Traces:** each payment trace shows several sibling client spans to the provider, each ending
  at the attempt timeout. The retry pattern is visible in one trace.
- **Logs:**
  - Polly's warnings for retries and timeouts.
  - The new "Payment provider could not authorise payment" error.
  - No log lines at all from the provider, so the slowness only shows from the client side, as
    with a real third party.
- **What stays healthy:** ledger-api latency, settlement and queue depth. These rule out the
  look-alike causes (the database, the queue) that the next two scenarios use.

### Harness: a console project, `src/ScenarioHarness`
It is a small console app in the solution, run with
`dotnet run --project src/ScenarioHarness -- <apply|trigger|reset> [scenario]`. It uses the generic
host (`Host.CreateApplicationBuilder`) for dependency injection, configuration, logging and
`IHttpClientFactory`, the same way the lab's services do:
- **`apply`** (`Worktree.Apply`) runs `git worktree add --detach ../incident-hero-scenario HEAD`,
  then `git apply` with the defect patch, then prints the command that starts the lab from the
  worktree. It stops if the worktree already exists. If the patch fails, it removes the worktree
  before stopping.
- **`trigger <scenario>`** (`TriggerCommand`) finds the one trigger file in the scenario's folder
  and runs the kind of trigger that file name belongs to. For provider-timeouts that is
  `wiremock.json`, a WireMock mapping for `POST /authorize` with a 10 s delay and a higher priority
  than the default stub, which `WireMockTrigger` posts to `http://localhost:9091/__admin/mappings`.
  A refused connection means the lab isn't running, and produces the spec's message.
- **`reset`** (`Worktree.Reset`) runs `git worktree remove --force` on the worktree.

Triggers are kinds, not scenarios. Each kind of trigger implements `ITrigger`: the trigger file
name it runs, and how to run it. Scenarios that trigger their fault the same way differ only in
the file's contents, so a new scenario that reuses a kind needs only its folder, and a new kind is
one class and one registration. Each kind is registered explicitly in `AddScenarioHarness`, and
`TriggerCommand` takes them all as `IEnumerable<ITrigger>`:
- DI rather than a hand-built list, because triggers have dependencies (an `HttpClient` now, a
  RabbitMQ connection and a connection string later) that the container supplies.
- Explicit registrations rather than assembly scanning, so the set of triggers can be read in one
  place and nothing is picked up by accident.
- Picked by file name, not by a key per scenario or a manifest: the scenario's folder already says
  which kind it uses. A manifest can come later if scoring needs metadata.

`TriggerCommand` refuses a scenario with no trigger file or more than one, and two triggers that
claim the same file name. Only the WireMock kind exists so far; the RabbitMQ and SQL kinds come
with the scenarios that need them.

Alternatives:
- **A file-based C# app (`dotnet run harness.cs`).** It needs no project file, but it sits outside
  the solution, so `dotnet build` and `dotnet format` would never check it. A project gets the
  quality gates for free.
- **A PowerShell script.** It runs on any OS, but it's a second language in a C# repo.

### Scenario folder layout
```
scenarios/provider-timeouts/
  defect.patch     the bug, as `git diff` output against main
  fix.patch        the reference fix, applies on top of defect.patch
  wiremock.json    the trigger: the WireMock mapping WireMockTrigger posts
  runbook.md       symptoms, where to look, root cause, fix
```
The worktree sits beside the repo (`../incident-hero-scenario`), not inside it, so nested project
files never confuse `dotnet build`, `dotnet format` or `git status` in the main checkout. You
create the patches by committing the bug, then the fix, in a scratch worktree, and saving each
`git diff`.

### Tests
The tests that start the lab are in `tests/IncidentHero.IntegrationTests`; `ScenarioPatchTests`
and `TriggerCommandTests`, which need only git, are in `tests/ScenarioHarness.Tests`, so they can
run in seconds without Docker. Each test class that changes the stubbed provider gets its own
`AppHostFixture`, so it has its own AppHost and its own provider, and one test's slow or failing
provider can't reach another class's payments. The classes that only read from the lab share one
through the `SharedLab` collection.
- **`ProviderTimeoutsTests`**, the regression test
  (`Slow_provider_fails_the_payment_within_3_seconds_with_at_most_3_calls`):
  1. Posts one healthy payment first, so the timing measures the provider budget rather than
     payments-api's first request.
  2. Posts the 10 s delay mapping to its own provider's admin endpoint.
  3. Posts one payment with a 10 s client timeout.
  4. Asserts a 5xx within 3 s (plus a small margin for the test runner).
  5. Asserts at most 3 requests for that payment in WireMock's request log
     (`/__admin/requests`), matched by the Idempotency-Key header that payments-api forwards.
  6. Asserts the payment's account has no ledger entry.

  With the defect, the payment takes up to 60 s, so the client gives up at 10 s and the test
  fails. With the fix, it passes. One payment is far below the breaker's minimum throughput (100),
  so the breaker can't hide the timing.

  The same class holds the telemetry test
  (`Slow_provider_calls_show_in_the_payments_trace_and_logs`): 3 client spans to the provider in
  the payment's trace, and the retries and timeouts in payments-api's logs.
- **`PaymentAuthorisationTests`**: the provider authorises before the ledger records; a failing
  provider gives a 5xx with nothing recorded and no PaymentAccepted event published; invalid
  payments never reach the provider. The published-event check reads the `settlement` queue's
  publish count from RabbitMQ's management API (`SettlementQueueStats`), because
  settlement-worker consumes the events themselves.
- **`PaymentProviderTests`**: the stub answers straight away by default, and a mapping slows it
  down or makes it fail without a restart.
- **`ScenarioPatchTests`**, for each scenario folder, with no AppHost (it needs only `git`, which
  CI has):
  1. Creates a temporary worktree.
  2. Checks the defect patch with `git apply --check`, applies it, then checks the fix the same
     way.
  3. Removes the worktree.

- **`TriggerCommandTests`**, with no AppHost: with fake triggers in a temporary scenarios folder,
  the command runs the trigger whose file is there, and refuses no trigger file, two trigger files,
  an unknown scenario, a scenario name that is a path, and two triggers for the same file. Then,
  with the harness's real registrations, every scenario folder has exactly one trigger file the
  harness can run.

A test for the full "defect fails, fix passes" pair would have to build and run a second copy of
the lab inside a test. That is done by hand in the verification task, not in CI.

## Under the hood
- **The standard resilience handler** is a Polly pipeline wrapped around each outgoing HTTP call,
  with five layers from outside in: rate limiter, total timeout, retry, circuit breaker, attempt
  timeout.
  - The attempt timeout cancels one try, and the retry then starts another.
  - The total timeout caps all tries together.
  - So the worst-case wait is `min(total, (retries + 1) × attempt + backoff)`, and the worst-case
    load on the provider is `retries + 1` calls per request. The defect raises both.
  - The circuit breaker counts failures over a sampling window. Above the failure ratio, and with
    enough calls, it opens and rejects calls instantly for the break duration.
  - Settings are named options. A handler added to one client reads `"<client name>-standard"`
    (a typed client is named after its type). The handler added to every client through
    `ConfigureHttpClientDefaults` reads `"-standard"`, so it can't be tuned for one client:
    that client has to remove it and add its own.
- **Polly telemetry** comes with `Microsoft.Extensions.Http.Resilience`:
  - Every retry, timeout and breaker change is logged and counted on the `Polly` meter.
  - OpenTelemetry only exports meters it has been told about, hence `AddMeter("Polly")`.
- **WireMock** matches each request against its mappings, highest priority first, and replies
  with the matched response, after any configured delay.
  - The admin API (`/__admin/mappings`, `/__admin/requests`) adds mappings and lists received
    requests while the server runs. That is both the trigger and the test's call counter.
  - `WireMock.Net.Aspire` runs the container, waits for its health check, and posts the C#
    mappings once it's up.
- **git worktree** checks out a second working copy that shares the repository's objects and
  history. It's fast, needs no clone, and `git worktree remove` deletes it cleanly. `git apply`
  applies a `git diff` without committing, and `--check` tries it without changing anything.
- **Aspire service discovery**: `WithReference(provider)` puts the provider's address into
  payments-api's configuration (`services__payment-provider__http__0`). `https+http://` names
  prefer HTTPS when the resource has it. WireMock only serves HTTP, so HTTP is used.

## Risks / Trade-offs
- [`WireMock.Net.Aspire` is built against Aspire 13.6, and a future Aspire major may break it
  before WireMock.Net catches up] → it was checked with Aspire 17. Dependabot's build would show a
  break, and the fallback is `AddContainer` with the same image and admin API, with no other
  design change.
- [The circuit breaker masks the slowness most of the time, so under load the fault looks like
  a provider outage with fast failures, and the fix looks much the same at a glance] → that's
  real behaviour, and worth the agent learning. The runbook tells the two apart by the 10 s p95,
  the pile-ups and the breaker closing, and the regression test stays below the breaker's minimum
  throughput, so it sees the timing directly.
- [Port 9091 may already be in use on the desktop] → it's one constant in the AppHost and the
  harness. Change both if needed.
- [The main lab and the scenario lab can't run at the same time, because the fixed ports (3000,
  9091) clash] → run one at a time. The harness prints this when it applies a scenario.
- [The Postgres data volume is shared between the main and scenario labs] → harmless for this
  scenario, which writes no different data. Revisit for missing-index, which changes the schema.
- [The regression test is visible to a future agent working in the worktree] → out of scope until
  phase 4 (see the proposal).

## Migration Plan
Nothing to migrate. The provider is new and payments-api starts calling it in the same change. To
roll back, revert the change: no data or schema is touched.
