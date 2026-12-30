# incident-hero

[![CI](https://github.com/rPartu/incident-hero/actions/workflows/ci.yml/badge.svg)](https://github.com/rPartu/incident-hero/actions/workflows/ci.yml)
[![CodeQL](https://github.com/rPartu/incident-hero/actions/workflows/codeql.yml/badge.svg)](https://github.com/rPartu/incident-hero/actions/workflows/codeql.yml)

An AI agent that does the first hour of an on-call shift: it reads logs, metrics and traces from a running system, names the root cause with evidence, proposes a fix, waits for a human to approve it, applies it, checks the fault has cleared and drafts the postmortem.

It also learns: after each incident it distils a few lessons into a small, curated memory, and brings back only the lessons that matter for the next incident.

Built in C# with [Microsoft Agent Framework](https://github.com/microsoft/agent-framework), running entirely on local models through [Ollama](https://ollama.com). It costs nothing to run.

I'm building it in public as part of my move from senior software engineer to AI engineer. Each phase ends with a git tag and a write-up with real numbers, failures included.

## How it's scored

The repo includes a test environment with planted faults: a small payments system (a payments API, a ledger API and a settlement worker on a queue). Every planted fault has a known root cause, so every diagnosis the agent makes is either right or wrong. Each scenario is run at least three times, because one run of a non-deterministic system is not a result.

Planned fault scenarios (the first three arrive in phase 0, the rest in phase 2):

| Scenario | What goes wrong |
| --- | --- |
| Provider timeouts | A third-party payment provider slows down and retries pile up |
| Missing index | A query slows down after a schema change |
| Poison message | One bad message keeps failing and is never set aside |
| Bad config rollout | A configuration change or feature flag starts causing errors |
| Consumer lag | The settlement worker falls behind the queue |

For each run the eval records whether the root cause was right, the tool calls made, tokens, latency and model.

## Phases

| Phase | What ships | Status |
| --- | --- | --- |
| 0. Infrastructure | .NET Aspire payments services, a settlement worker, Postgres, OpenTelemetry, Grafana; fault injection and five scenarios with runbooks | In progress |
| 1. Diagnosis | Agent that queries logs, metrics and traces through Grafana's MCP server; structured diagnosis from a CLI; golden test set | In progress |
| 2. Evaluation | Eval runner, repeated runs, comparison across local model sizes, error analysis, CI gate | Planned |
| 3. Context | Runbook retrieval (pgvector, hybrid search, reranking), lesson memory with a token budget, prompt-injection tests | Planned |
| 4. Orchestration | One generalist agent vs specialist sub-agents for logs, metrics and traces; human approval of fixes; checkpoints | Planned |
| 5. Hardening | Prompt-injection tests on log lines, token and latency budgets per incident, routing between model sizes; postmortems that feed the lesson memory, and a test that the learning actually helps | Planned |

## Stack

- C# / .NET, .NET Aspire
- Microsoft Agent Framework, Microsoft.Extensions.AI
- Ollama (local models)
- OpenTelemetry, Grafana (Loki, Prometheus, Tempo)
- PostgreSQL

## Code structure

`LedgerApi` and `PaymentsApi` are organised by technical layer: `Contracts/` (request/response
DTOs), `Data/` (EF Core entity, `DbContext` and store) or `Clients/` (the `HttpClient` wrapper for
calling another service), and `Endpoints/` (one `Map*Endpoints` extension method per route group).
`Program.cs` is just a composition root that wires these together.

This fits today because each service has one aggregate and a couple of trivial use-cases. The
alternative, feature folders (a `Ledger/RecordEntry/`, `Ledger/GetBalance/` per use-case, each
holding its own request, handler and response together), pays off once a service has many
independently-evolving use-cases — splitting by layer here instead would mostly produce folders
with one file each, structure without payoff. If a service grows enough features that unrelated
changes keep colliding in the same `Endpoints/`/`Data/` files, that's the signal to switch.

## Running it

Prerequisites:

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) (the version is pinned in `global.json`)
- Aspire project templates: `dotnet new install Aspire.ProjectTemplates`
- [Docker Desktop](https://www.docker.com/products/docker-desktop/), running, for the ledger's Postgres container

Start the lab (payments-api, ledger-api, settlement-worker, the load generator, the stubbed payment provider, RabbitMQ, Grafana and the Aspire dashboard):

```bash
dotnet run --project src/IncidentHero.AppHost
```

The first run asks to trust the ASP.NET Core development certificate, because the services and
the dashboard use https. The console prints the dashboard link, including a login token. Open it
to see the services running and their console output. Logs, traces and metrics don't go to the
Aspire dashboard; they go to Grafana (see below). The RabbitMQ resource's details
pane has the management UI's address, where you can see the `settlement` and
`settlement-dead-letter` queues and publish messages by hand.

Then send requests from [`requests.http`](requests.http) with Visual Studio, VS Code (REST Client
extension) or Rider. It has one request per scenario, each with the expected result in its
comment. For example, post the "Valid payment" request, then open Grafana (below) and look for
its trace under **Explore**, **Tempo**: one trace covers payments-api, its call to the payment
provider, ledger-api and settlement-worker, including a database span for the ledger's query.
payments-api asks the payment provider to authorise each payment before the ledger records it, and
publishes a `PaymentAccepted` message to the `settlement` queue right
after writing the ledger entry; settlement-worker consumes it and marks the entry settled. A
message that can't be processed is redelivered until it hits the queue's delivery limit, then moves
to the `settlement-dead-letter` queue instead of looping forever.

Known gap: if payments-api crashes between the ledger write and the publish, that `PaymentAccepted`
event is lost and the entry is never settled. A transactional outbox would close this gap - it's how
I'd do it in production - but it means a relay process and idempotent delivery downstream, which is
more than this learning project needs right now. Left as a deliberate simplicity trade-off, not an
oversight.

The ledger stores entries in Postgres, in a named Docker volume, so data survives an AppHost
restart. To start a recording from a clean ledger, stop the AppHost first, then wipe the volume:

```bash
docker volume rm incident-hero-ledgerdb-data
```

## Payment provider

The lab's third-party payment provider is a stub: a [WireMock.Net](https://github.com/WireMock-Net/WireMock.Net)
container (`payment-provider` in the dashboard) on <http://localhost:9091>. It answers
`POST /authorize` with success. Like a real third party it sends no telemetry, so what you see of it
comes from payments-api's side of the calls.

payments-api gives the provider a fixed budget: 1 s per attempt, 3 s in total, 2 retries 100 ms
apart. A slow or failing provider fails the payment with a 502 within 3 s, rather than holding the
request open.

WireMock's admin API at <http://localhost:9091/__admin> changes how the provider answers while the
lab runs. That's how scenario triggers slow it down, and how [`requests.http`](requests.http)
switches its errors on and off. `GET /__admin/requests` lists the calls it has received. Restarting
the lab resets it.

## Telemetry

The services send logs, traces and metrics to one `grafana/otel-lgtm` container (Grafana, Loki,
Prometheus, Tempo and an OpenTelemetry collector). It's the same data the incident agent will query
by API later.

- Grafana: <http://localhost:3000> (no login needed). The **Incident Hero overview**
  dashboard shows request rate, error rate and p95 latency per service, and the depth of the
  `settlement` and `settlement-dead-letter` queues. Metrics are exported about once a minute, so the
  panels trail the traffic by a minute or two.
- [`telemetry.http`](telemetry.http) has saved queries against Loki (LogQL), Prometheus (PromQL) and
  Tempo, sent through Grafana's datasource proxy. Take a `trace_id` from a log line and paste it
  into the last request to open that trace.
- Queue depth is scraped from RabbitMQ by the collector, so it keeps working when
  settlement-worker is stopped. The extra collector config and the dashboard live in
  [`grafana/`](grafana).

## Load

The AppHost starts a `load-generator` that posts payments to payments-api at a steady rate, so the
lab always has traffic and every recording has a healthy baseline to compare a fault against. It
doesn't wait for responses, so a slow system shows up as higher latency, not as a lower send rate.
It doesn't retry either.

| Setting | Default | Where |
| --- | --- | --- |
| Payments per second | 20 | `paymentsPerSecond` in `AppHost.cs` (`Load__PaymentsPerSecond`) |
| Accounts | 50 | `accountCount` in `AppHost.cs` (`Load__AccountCount`) |

At the default rate the ledger gains about 12,000 entries and Loki about 50,000 log lines every
10 minutes. The generator doesn't run under `dotnet test`. To start from an empty ledger, use the
volume-wipe command above.

To check the achieved rate, count the generator's HTTP client calls to payments-api in Prometheus
(the generator's own telemetry export also shows up as a client call, so filter on https):

```promql
sum(rate(http_client_request_duration_seconds_count{service_name="load-generator",url_scheme="https"}[2m]))
```

## Running a scenario

Each fault scenario lives in [`scenarios/<name>/`](scenarios): the defect as a patch
(`defect.patch`), the reference fix (`fix.patch`, applied on top of the defect), an answer key
(`answer-key.md`: the symptoms, the root cause, the fix and how to grade one) and one trigger file,
whose name says how the harness sets the fault off:
`wiremock.json` is a mapping posted to the stubbed payment provider.

The scenario harness plants the defect in a workspace beside this repo,
`../incident-hero-workspace`, so this checkout never changes. The workspace holds only what an
engineer on call would have: the lab's code (`src/`, the integration tests, the Grafana files and
the build files) at the current commit, with the defect already in it, as a fresh git repository
with a single commit. It has none of this repo's history, docs, scenarios or harness, so nothing in
it points to the planted fault. `apply` builds from the last commit, not from uncommitted edits, and
prints which commit it used.

Investigating doesn't need the answer key: [`runbooks/`](runbooks) holds general runbooks, such as
[a slow dependency](runbooks/slow-dependency.md), [a slow database](runbooks/slow-database.md) and
[failing messages](runbooks/failing-messages.md), which say what to look at and which queries tell
look-alike causes apart, without naming any scenario or its fix. They aren't in the workspace
either: an investigator gets them separately, and later the agent gets them through a tool.

| Scenario | Trigger |
| --- | --- |
| `provider-timeouts` | The payment provider takes 10 s per authorisation |

Run the lab from one place at a time: the main lab and the scenario lab both use ports 3000
(Grafana), 8000 (its MCP server) and 9091 (the payment provider). So stop the main lab first, then from this repo:

```bash
dotnet run --project src/ScenarioHarness -- apply provider-timeouts
```

Start the lab from the workspace, so it runs the code with the defect:

```bash
dotnet run --project ../incident-hero-workspace/src/IncidentHero.AppHost
```

Once it's up, set the fault off from this repo, in another terminal:

```bash
dotnet run --project src/ScenarioHarness -- trigger provider-timeouts
```

Then watch it in Grafana; the scenario's answer key says what you should see. A trigger that changes
the payment provider lasts until the lab restarts; one that changes the ledger database lasts until
reset. When you're done, stop the lab and reset:

```bash
dotnet run --project src/ScenarioHarness -- reset
```

Reset removes the workspace, discarding anything changed in it, and the ledger's Postgres volume.
Both labs share that volume, so a scenario can leave a changed schema and its own data in it; the
next lab start creates the ledger database from scratch. Reset refuses, changing nothing, while a
container still uses the volume.

## Diagnosing an incident

The incident agent (`src/IncidentHero.Agent`) investigates the running lab with a local model and
names the component at fault and the category of fault, with evidence. When nothing is wrong, it can
say so: the component is `none` and the category `no-fault`. It writes its own LogQL,
PromQL and TraceQL queries and runs them through [Grafana's MCP server](https://github.com/grafana/mcp-grafana),
which the lab starts in a container on port 8000, with read tools only. It only reads telemetry and
never changes the lab.

| Folder | What it holds |
| --- | --- |
| `Agents/` | The two agents, built with Microsoft Agent Framework, each with its prompt, and their registration |
| `Agents/Investigator/Tools/` | The connection to the MCP server, a wrapper that gives every tool the same names for its time range, and one that numbers, limits and records each call |
| `Analysis/` | The structured answer and the check of its citations |
| `Runs/` | The investigate-then-answer run, what it prints, and the record it leaves |
| `Incident/`, `Configuration/` | The time window under investigation, and the settings |

It needs [Ollama](https://ollama.com) running on the same machine, with the models named in
[`appsettings.json`](src/IncidentHero.Agent/appsettings.json). There are two agents, one that
investigates and an analyst that writes the structured answer, each with its own section. Both use
`qwen3.5:4b`, chosen to fit a GPU with 8 GB together with a 32K-token context:

```bash
ollama pull qwen3.5:4b
```

The model needs the GPU to itself: with a game running on it, Ollama can take minutes to answer, and
the agent gives up after 5.

With the lab running (the main lab, or a scenario's lab from the workspace), from this repo:

```bash
dotnet run --project src/IncidentHero.Agent -- diagnose --window 10m
```

`--window` is how far back from now to look (10 minutes if left out); `--from <time> --to <time>`
gives a fixed range instead. The same length just before the window is the baseline the agent
compares against, so let the lab run for more than twice the window first: otherwise the baseline is
the lab starting up. Each run is saved in `artifacts/runs/<time>/` (ignored by git):
`diagnosis.json`, and `run.json` with every query the agent sent, exactly what it got back, how many
calls failed, tokens and duration. Evidence the agent cites that isn't in the output of the query it
names, or that names a query without a result, is listed under `inventedEvidence`.
A `no-fault` answer always has the component `none`: if the model named one, it is in `run.json` as
`replacedComponent`.

The agent is kept out of the scenario workspace, like the harness: its instructions would tell the
code under investigation what it looks for.

## Quality gates

Every change must pass three checks, locally and in CI ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) on every pull request:

```bash
dotnet build
dotnet format --verify-no-changes
dotnet test
```

- `dotnet build` fails on any compiler or analyser warning (`Directory.Build.props` turns warnings into errors).
- `dotnet format --verify-no-changes` fails when code doesn't match `.editorconfig`; run `dotnet format` to fix it.
- `dotnet test` runs all four test projects in `tests/`. They use xUnit v3 on Microsoft.Testing.Platform
  (set in `global.json`), so a test project is an executable and `dotnet test` takes `--project`.

| Project | What it tests | Needs |
| --- | --- | --- |
| [`IncidentHero.IntegrationTests`](tests/IncidentHero.IntegrationTests) | The services' behaviour, through the whole lab: classes that change the stubbed provider start their own, the rest share one | Docker; about 1 minute |
| [`IncidentHero.Agent.Tests`](tests/IncidentHero.Agent.Tests) | The incident agent. `Unit/`: the citation check, the incident window and the console report. `Integration/`: whole runs with a scripted model, and its tools, through an MCP server in memory or in a lab started for the test | Docker for `GrafanaLabTests`; about 2 minutes. No Ollama |
| [`ScenarioHarness.Tests`](tests/ScenarioHarness.Tests) | The scenario harness; that every scenario's patches still apply and it has one trigger file; and that the workspace built for it holds no answer-key file, nothing naming a scenario, and a single commit | git; a few seconds |
| [`Scenarios.RegressionTests`](tests/Scenarios.RegressionTests) | Each scenario's regression test: fails with its defect, passes with its fix. Tagged with the scenario's name, and kept out of the workspace the agent sees | Docker; about 1 minute |

The services are tested only through the lab, not with unit tests: what matters here is how they
behave together, and the lab is what the agent will investigate. To run one project, for example
the fast one while working on the harness:

```bash
dotnet test --project tests/ScenarioHarness.Tests
```

Options after `--` go to xUnit, for example one class:

```bash
dotnet test --project tests/IncidentHero.IntegrationTests -- --filter-class IncidentHero.IntegrationTests.PaymentTests
```

the agent's tests that need no Docker:

```bash
dotnet test --project tests/IncidentHero.Agent.Tests -- --filter-not-class IncidentHero.Agent.Tests.Integration.GrafanaLabTests
```

or one scenario's regression tests:

```bash
dotnet test --project tests/Scenarios.RegressionTests -- --filter-trait "Scenario=provider-timeouts"
```

## Licence

MIT. See [LICENSE](LICENSE).
