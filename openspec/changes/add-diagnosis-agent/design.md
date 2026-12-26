# Design

## Context
Phase 0 left a lab with three planted faults and an answer key for each. All of the lab's
telemetry lands in one `grafana/otel-lgtm` container, and Grafana's datasource proxy on port 3000
answers LogQL, PromQL and Tempo queries over HTTP with no login. `telemetry.http` and the
integration tests' `Support/Telemetry.cs` already query it that way.

The scenario harness builds `../incident-hero-workspace` from a whitelist of paths, and the lab
for a scenario is started from there. The whitelist includes all of `src/` except
`src/ScenarioHarness`, and only `tests/IncidentHero.IntegrationTests` from `tests/`.

The answer keys show how large the raw data gets and where each fault's deciding evidence sits:

| Scenario | Telemetry volume | Deciding evidence |
| --- | --- | --- |
| provider-timeouts | thousands of error lines | a 10 s timeout inside Polly's attempt message; 2-3 sequential 10 s client spans per slow payment; circuit-breaker events and in-flight calls that swing |
| missing-index | no errors at all | one route's p95 up while the other's is flat; one database query, by its text, taking ~200 of ~230 ms |
| poison-message | ~190,000 log lines a minute | 404s only (no 5xx); one EntryId in every warning; one unacked message and an empty dead-letter queue; traces rooted at the consumer |

No raw dump of any of those fits a small model's context, and in two of them the deciding fact is a
value inside a log line's fields, not the line count. That shapes the tools.

MAF has been GA since April 2026. `Microsoft.Agents.AI` 1.29.0 (stable) targets net11.0 and builds
on `Microsoft.Extensions.AI` 11.0.1. `OllamaSharp` 5.5.7 implements `IChatClient` and depends on
`Microsoft.Extensions.AI` 11.1.0. `Microsoft.Extensions.AI.Ollama` stopped at a 9.7 preview.

## Goals / Non-Goals

**Goals**
- A `diagnose` command that investigates the running lab and saves a structured, cited diagnosis
  and a full run record.
- Three tools whose output is small, factual, citable and deterministic for a given input.
- Summaries computed by code that can be tested without a lab or a model, and that a recorded
  snapshot can feed in Phase 2 without changing them.

**Non-Goals**
- Reading code, proposing fixes, runbooks, memory, MCP, sub-agents (see the proposal).
- Getting the diagnosis right in every run. This change makes a diagnosis possible and gradable.
  Accuracy is measured in Phase 2.
- Snapshot recording and replay. Only the seam for it, `ITelemetrySource`, is built here.

## Decisions

### 1. A console app in the solution, run from this repo
`src/IncidentHero.Agent` is an `Exe` project using the generic host
(`Host.CreateApplicationBuilder`), like `ScenarioHarness`: configuration from `appsettings.json`
and environment variables, logging to the console, typed `HttpClient`s. Arguments are read by hand
(`diagnose`, `--window <minutes>m`), as the harness does, so there's no command-line package.

The alternatives, and why not:
- **A resource in the AppHost.** For a scenario, the AppHost runs from the workspace. The agent
  would start inside the lab with the defect, restart with it, and be copied with it.
- **A separate repository.** It would lose the central package versions, the CI gates and the
  harness's paths, and need its own tags.
- **A hosted web API, or MAF's DevUI.** Both are still preview in MAF, and a CLI is all Phase 1
  needs.

### 2. The workspace leaves the agent out, and the leak test checks it
`Workspace.IncludedPaths` gains `:(exclude)src/IncidentHero.Agent`, next to the harness's line.
The agent's tests go in `tests/IncidentHero.Agent.Tests`, which the whitelist already leaves out.
`KeepProjectsThatExist` already drops missing projects from the workspace's copy of the solution
file.

The leak test lists answer-key paths independently of the whitelist. Both agent folders are added
to that list, so a later change to the whitelist that lets them in fails the test, naming the file.
The prompt and the category list are what would leak: they would tell the agent in the workspace
what the agent is looking for.

### 3. The model behind `IChatClient`, from configuration
```json
"Agent": {
  "Ollama": { "Endpoint": "http://localhost:11434", "Model": "qwen3:8b" },
  "Grafana": { "BaseAddress": "http://localhost:3000" },
  "MaxToolCalls": 15
}
```
`new OllamaApiClient(endpoint, model)` is the `IChatClient`. Nothing else in the code knows it's
Ollama, so a different provider later is one line in `Program.cs`. The starting model is a guess
to be confirmed in task 1.3: an 8B-class model with reliable tool calling that fits a consumer
GPU. Comparing models is Phase 2.

Ollama runs on the host, not in the AppHost, for two reasons. The GPU is far easier to reach from
a native install on Windows than from a container. And the model isn't part of the lab: restarting
the lab must not unload it.

### 4. `ITelemetrySource`: a few coarse, backend-neutral questions
The summaries are pure functions over what `ITelemetrySource` returns. The interface asks for data
in the shape the summaries need, not in LogQL or PromQL:

```csharp
public interface ITelemetrySource
{
    Task<IReadOnlyList<LogGroup>> CountLogsAsync(LogFilter filter, TimeWindow window, CancellationToken ct);
    Task<IReadOnlyList<LogRecord>> SampleLogsAsync(LogFilter filter, TimeWindow window, int limit, CancellationToken ct);
    Task<IReadOnlyList<FieldValueCount>> CountFieldValuesAsync(LogFilter filter, string field, TimeWindow window, CancellationToken ct);
    Task<IReadOnlyList<MetricSeries>> GetSignalAsync(Signal signal, TimeWindow window, CancellationToken ct);
    Task<IReadOnlyList<string>> FindTracesAsync(TraceFilter filter, TimeWindow window, int limit, CancellationToken ct);
    Task<Trace?> GetTraceAsync(string traceId, CancellationToken ct);
}
```

`GrafanaTelemetrySource` is the live implementation, translating each question into Loki,
Prometheus or Tempo calls through the datasource proxy (decisions 5-7 give the queries). Phase 2's
replay implementation answers the same questions from a snapshot.

Why not hand the summaries the raw lines: the poison-message loop writes about 1.9 million lines in
10 minutes. Counting has to happen in Loki, so the interface has to be able to ask for counts.

Why not let the interface take query strings: replay would then need a LogQL and PromQL engine.

### 5. Logs: counts in Loki, templates from a sample, field values counted per template
One call to the logs tool makes these requests:
1. **Counts by service and level**, for both windows, with a metric query:
   `sum by (service_name, detected_level) (count_over_time({service_name=~".+"} <filters> [<window>]))`
   evaluated once at the end of each window.
2. **Templates.** If Loki holds the message template as structured metadata (the .NET
   OpenTelemetry logger exports it as `{OriginalFormat}`; task 1.1 checks what name Loki gives
   it), templates are counted the same way, grouped by that field. If it doesn't, a sample of the
   newest 1,000 matching lines is taken, each body is turned into a template by replacing GUIDs,
   numbers, hex IDs and quoted strings with `<id>`/`<n>`/`<s>`, and each distinct template is
   counted with a line filter on its longest literal part. The first is much simpler, which is why
   task 1.1 checks it before anything is built on it.
3. **Per template (the top 10 by change):**
   - level;
   - first seen, from the oldest sample line;
   - top exception type and message (`exception_type`, `exception_message`);
   - an example `trace_id`;
   - for each structured field, the number of distinct values and the top 3 values with their
     share, with `topk(3, sum by (<field>) (count_over_time(...)))`.

   Fields that are present on every line (service, level, trace and span IDs, scope) are left
   out of the field list.

Ordering: by the absolute change in count from the baseline, then by name. A template absent in the
baseline counts its whole incident count as change.

What the model would see for poison-message (the numbers are illustrative; the templates are the
lab's real ones):

```
logs  incident 11:20-11:30  baseline 11:10-11:20  (counts per 10 min)
service            level    incident   baseline
ledger-api         warn      191,400          0
settlement-worker  warn      190,950          0
(4 unchanged rows hidden)

[L-7c1e] ledger-api warn  "Settle requested for unknown entry {EntryId}"  191,400 (was 0)  first 11:20:04
   EntryId: 1 distinct  9f2c…e41 100%
   example trace 3b7a…
[L-a04d] settlement-worker warn  "Failed to settle delivery {DeliveryTag} (redelivered: {Redelivered}); it will be redelivered"  190,950 (was 0)
   Redelivered: 1 distinct  true 100%    DeliveryTag: 190,950 distinct
   exception HttpRequestException  "Response status code does not indicate success: 404 (Not Found)."
   example trace 51d0…
```

### 6. Metrics: a fixed catalogue of PromQL, read as series
The tool has no query argument. Small models write wrong PromQL often enough to waste most of a
run, and a catalogue is what makes replay possible: a snapshot records these series and nothing
else. Each `Signal` is one PromQL expression, evaluated with `query_range` over the incident
window and the baseline at a 30 s step (services export metrics about once a minute):

| Signal | PromQL (per window, `[1m]` rates) | Row key |
| --- | --- | --- |
| HTTP server rate by status class | `sum by (service_name, http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count[1m]))` | service, route, status |
| HTTP server p95 | `histogram_quantile(0.95, sum by (le, service_name, http_route) (rate(http_server_request_duration_seconds_bucket[1m])))` | service, route |
| HTTP client rate and p95 | the same pair on `http_client_request_duration_seconds`, by `server_address`, `server_port` | service, destination |
| HTTP client in flight | `sum by (service_name, server_address, server_port) (http_client_active_requests)` | service, destination |
| Database operation p95 | `histogram_quantile(0.95, sum by (le, service_name) (rate(db_client_operation_duration_seconds_bucket[1m])))` | service |
| Database in flight, connections | `sum by (service_name) (db_client_operation_npgsql_executing)`, `sum by (service_name) (db_client_connection_count)` | service |
| Resilience events | `sum by (service_name, pipeline_name, event_name) (increase(resilience_polly_strategy_events_total[1m]))` | service, pipeline, event |
| Queues | `sum by (queue) (rabbitmq_detailed_queue_messages_ready)`, the same for `_unacked` | queue |

Status codes are kept individually (200, 404, 502), so 4xx and 5xx can never be folded together
the way the dashboard's error panel does. The telemetry collector's own export calls are dropped
by destination port.

"Changed" means the incident mean differs from the baseline mean by more than 20% and by more than
a small absolute floor per unit (1/s, 5 ms, 1 message), so noise around zero is hidden. Each row
shows baseline mean, incident mean, and min/max/last in the incident window. The trend is one word:
- **steady** if max − min is under 20% of the mean;
- **swinging** if the value crosses its mean at least 4 times with max over twice the mean;
- otherwise **rising** or **falling**, by comparing the first and last thirds.

Plain rules like these can be wrong, but they are easy to read and to test. The run record keeps
the raw series, so a misleading trend word can be found.

### 7. Traces: a capped sample of full traces, grouped by shape
1. `FindTracesAsync` sends a TraceQL search through Tempo's `/api/search` with the tool's filters
   (`resource.service.name`, `span.http.route`, `duration >`, `status = error`) and a limit of 40.
   With no filter, it asks for the slowest root spans in the window and for error traces, 20 each.
2. Each trace is fetched in full (`/api/traces/<id>`).
3. A trace's **shape** is its tree of `service:operation` names, with consecutive identical siblings
   collapsed to `×n`, for example
   `load-generator:POST → payments-api:POST /payments → payments-api:POST :9091 ×3 [TaskCanceledException]`.
4. Per shape: count, p50 and p95 duration, the span with the largest self-time and its share, error
   status and exception types, `db.query.text` of any database span over 50 ms (cut to 300
   characters), and two example trace IDs.

The output says how many traces it looked at and that they are a sample. Shapes are ordered by
count × p95.

With a trace ID, the tool prints that trace as an indented tree. Each span shows service,
operation, duration and status, plus only these attributes when present: `http.route`,
`http.response.status_code`, `server.address`, `server.port`, `db.query.text`, `exception.type`,
`exception.message`, `messaging.destination.name`. Repeated siblings are collapsed past 3.

### 8. Shared rules, in one place
`SummaryBuilder` holds what all three tools share: the two windows, sorting by change, the
"N unchanged rows hidden" line, row IDs and the size cap.
- **Windows.** The incident window ends at the run's start time, fixed once per run, so every tool
  call in a run sees the same window. The baseline is the same length immediately before it.
- **Row IDs.** A prefix (`L`, `M`, `T`) and the first 4 hex digits of a SHA-256 of the row's key
  (service + template, signal + labels, shape). The same row gets the same ID in every call, and
  identical input gives identical output. A collision within a run (one in about 65,000 per pair)
  is detected, and the ID extended to 6 digits.
- **Cap.** 6,000 characters (about 1,500 tokens) per call. Rows are added in order until the next
  would pass the cap, then one line says how many were dropped.
- **Format.** Compact aligned text, as in decision 5, not JSON. It uses fewer tokens, and small
  models read it at least as well. The run record keeps the same text, so what the model saw is
  exactly what's stored.

### 9. The agent: one investigation, then one structured answer
`ChatClientAgent` gets the `IChatClient`, the instructions and three `AIFunction`s made with
`AIFunctionFactory.Create` from methods with `[Description]` attributes:
`summarize_logs`, `summarize_metrics` and `summarize_traces`. MAF wraps the client in a
function-invoking client by default, which runs the tool calls the model asks for and sends the
results back.

A run is two calls on one `AgentSession`:
1. `RunAsync(task)`: the task names the window and asks the agent to investigate, with tools.
   It ends when the model answers without a tool call, or at `MaxToolCalls`.
2. `RunAsync<Diagnosis>("Give your diagnosis.")`, with tools turned off for that call
   (`ChatToolMode.None`). MAF sends the JSON schema of `Diagnosis` as the response format, which
   OllamaSharp passes to Ollama's `format` field, and deserialises the answer.

Doing it in one call would require the model to use tools and constrained JSON in the same turn.
Ollama applies `format` to every turn, which can stop a small model from calling tools at all.
Task 4.1 checks this, and falls back to the two-call version.

The instructions say, in this order: what the lab is (service names and how they call each other,
no code details); the window; how to investigate (start with metrics for all services, then narrow
with logs and traces, compare with the baseline, check look-alikes before deciding); the category
list with one line each; and that each piece of evidence must cite a row ID or trace ID from a tool
result.

```csharp
public sealed record Diagnosis(
    string Component, Category Category, string Mechanism,
    IReadOnlyList<Evidence> Evidence, double Confidence);
public sealed record Evidence(string Id, string Observation);
```

`Category` is an enum, so the schema lists its values and a category that isn't on the list fails
deserialisation. The run is then recorded as failed with the raw answer kept (spec: the model
answers outside the format).

### 10. The category list
These are fixed here, written so that none of them names a scenario's mechanism:

| Category | Means |
| --- | --- |
| `dependency-slow` | something a service calls is slow, and the caller copes as designed |
| `dependency-failing` | something a service calls returns errors or is unreachable |
| `resilience-misconfigured` | timeouts, retries or circuit breakers set so they make a problem worse |
| `query-performance` | a database query is slow because of how it runs (plan, index, scan) |
| `database-contention` | locks, connection pool or database capacity limit throughput |
| `message-handling` | how a consumer acknowledges, retries or sets aside messages |
| `consumer-throughput` | a consumer can't keep up with its queue |
| `configuration-change` | a setting or feature flag changed what a service does |
| `code-defect` | application logic is wrong (an exception, a wrong result) |
| `resource-exhaustion` | CPU, memory, threads or disk run out |
| `traffic-change` | more, or different, incoming traffic than before |
| `data-problem` | the data itself is wrong, duplicated or unexpected |

The expected (component, category) for each scenario goes into its answer key in the golden test
set change, not here. For the record, the intent is provider-timeouts → payments-api /
`resilience-misconfigured`, missing-index → ledger-api / `query-performance`, poison-message →
settlement-worker / `message-handling`.

### 11. The run record, and the invented-evidence check
The tools write each call (name, arguments, the exact text returned, how long it took) into a
`RunRecorder`, which is registered as a singleton and created once per run. So the record doesn't
depend on MAF's internals. Token counts come from `AgentResponse.Usage` of both calls.

At the end, every `Evidence.Id` is looked up in the text the tools returned: a row ID must appear
as `[<id>]`, a trace ID anywhere. IDs not found are listed under `inventedEvidence`.

Output, in `artifacts/runs/<yyyyMMdd-HHmmss>/` under this repo (already ignored by git, and outside
the workspace): `diagnosis.json`, `run.json` (model, window, tool calls, usage, duration, invented
evidence, any failure), and the raw model answer if it failed to parse. The console prints the
diagnosis and the folder.

### 12. No telemetry from the agent
The agent doesn't reference `IncidentHero.ServiceDefaults` and registers no OpenTelemetry
exporter, so there's nothing to keep out of the lab's collector. Its logs go to the console. MAF
and `Microsoft.Extensions.AI` can emit OpenTelemetry for agent runs. Sending that to a separate
backend is worth doing in Phase 2 for latency analysis, and is left out here.

### 13. Failing early when Ollama or Grafana isn't there
Before the run starts, the agent calls Grafana's `/api/health` and Ollama's `/api/tags`. It checks
that the configured model is in the list. Each failure stops the run with the address, and for a
missing model the `ollama pull` command, and exits with code 1.

### 14. Tests
`tests/IncidentHero.Agent.Tests` (xUnit v3, like the others):
- **Summaries**, from small hand-written `ITelemetrySource` fakes: baseline comparison, hiding
  unchanged rows, row IDs stable across calls, the cap and its "dropped" line, trend words, log
  field values, trace shapes with collapsed repeats and consumer roots, 4xx kept apart from 5xx.
  The fakes are written to the spec's scenarios, not copied from a scenario's telemetry, so they
  carry no answer key into tests.
- **The agent loop**, with a scripted fake `IChatClient` that asks for a tool call and then
  answers with a diagnosis citing one real and one made-up ID. It checks the run record, the
  invented-evidence list and the failed-format path. No model needed.
- **`GrafanaTelemetrySource` against the lab**, in a class using the Aspire testing host, like the
  integration tests: post a payment and wait for its log counts, a metric series and its trace.
  It needs Docker, not Ollama.

Nothing in CI needs Ollama. A run against a real model happens only in the Check.

## Under the hood
- **`IChatClient`** (Microsoft.Extensions.AI) is the one interface for "send messages, get a
  response". OllamaSharp's `OllamaApiClient` implements it by calling Ollama's `/api/chat`,
  mapping messages, tool definitions and `ChatResponseFormat` to Ollama's JSON and back.
- **Function tools.** `AIFunctionFactory.Create(method)` reads a method's parameters and
  `[Description]` attributes and builds a JSON schema for it. That schema is what the model sees
  as the tool's definition. When the model replies with a tool call, `FunctionInvokingChatClient`
  deserialises the arguments, calls the method, adds the result as a tool message and calls the
  model again. It repeats until the model answers in text or hits the iteration limit.
  `ChatClientAgent` adds this client around the one you give it unless
  `UseProvidedChatClientAsIs` is set.
- **`ChatClientAgent` and `AgentSession`.** The agent holds instructions and tools. The session
  holds the conversation, so the second call sees everything the first did. `RunAsync<T>` asks for
  structured output: it generates a JSON schema for `T`, sets it as the response format, and
  deserialises the text into `AgentResponse<T>.Result`.
- **Ollama's `format`.** Given a JSON schema, Ollama constrains generation (grammar-based
  sampling), so the output parses by construction. But it applies to the whole turn, which is why
  decision 9 keeps it away from the tool-calling turns.
- **Loki structured metadata.** The otel-lgtm collector sends OTLP log attributes to Loki as
  structured metadata: per-line key/values that aren't stream labels. LogQL can filter on them
  after the selector (`| EntryId="..."`) and group metric queries by them (`sum by (EntryId)`), as
  the answer keys do. They are not indexed, so a query still reads every line in the window.
  That's fine at lab scale.
- **Tempo search.** `/api/search?q=<TraceQL>` returns matching trace IDs with a few spans each.
  `/api/traces/<id>` returns the full trace as OTLP JSON, which the tool walks into a tree by
  `parentSpanId`.

## Risks / Trade-offs
- **The template might not be in Loki.** The fallback (normalising sampled bodies) is more code and
  less exact. Task 1.1 settles which one is built.
- **Small models may ignore the tools, loop on one, or stop early.** `MaxToolCalls` bounds the
  loop, and the run record shows what happened. Better prompting is measured in Phase 2, not
  guessed at here.
- **The window is fixed by the operator.** Too short a window and the baseline is also inside the
  incident. Phase 2's `alert.json` gives a real start time. For now the Check waits about 5 minutes
  after the trigger and uses a 10 minute window, so the baseline is mostly healthy.
- **Sampling traces can miss a rare shape.** The default asks for both the slowest and the error
  traces. A shape that is neither won't show, and the output says it's a sample.
- **Trend words are heuristics.** Kept simple and tested. The raw series are in the run record.
- **The model can't run in this repo's CI or in a cloud container without a GPU.** The Check runs
  on the author's machine.

## Migration Plan
None: a new project, a new test project and one excluded path. Removing the change means
deleting the two projects and the line.

## Open Questions
- Which model to start with depends on the GPU memory of the machine that runs the Check (task 1.3).
