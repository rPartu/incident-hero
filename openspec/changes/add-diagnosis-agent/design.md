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

No raw dump of any of those fits a small model's context. Each answer key reaches its evidence
with a handful of LogQL, PromQL and TraceQL queries, most of them counting or grouping rather than
reading lines. That is what the agent is expected to do too.

MAF has been GA since April 2026. `Microsoft.Agents.AI` 1.29.0 (stable) targets net11.0 and builds
on `Microsoft.Extensions.AI` 11.0.1. `OllamaSharp` 5.5.7 implements `IChatClient` and depends on
`Microsoft.Extensions.AI` 11.1.0. `Microsoft.Extensions.AI.Ollama` stopped at a 9.7 preview.

## Goals / Non-Goals

**Goals**
- A `diagnose` command that investigates the running lab and saves a structured, cited diagnosis
  and a full run record.
- Three tools that run the agent's own LogQL, PromQL and TraceQL, give errors back so the agent
  can correct its queries, and keep every result small and deterministic.
- Formatting code that can be tested without a lab or a model.

**Non-Goals**
- Reading code, proposing fixes, runbooks, memory, MCP, sub-agents (see the proposal).
- Getting the diagnosis right in every run. This change makes a diagnosis possible and gradable.
  Accuracy is measured in Phase 2.
- Recording and replaying telemetry (decision 13 says what this change leaves room for).

**Assumptions** (from Roger's decision to let the agent write its own queries, not spelled out
by him, so stated here):
- It covers all three backends: the agent writes LogQL, PromQL and TraceQL alike. No tool takes
  predefined filters.
- Results are still compacted and capped before they reach the model. The tools don't decide
  what to ask, only how much of the answer fits.

## Decisions

### 1. A console app in the solution, run from this repo
`src/IncidentHero.Agent` is an `Exe` project using the generic host
(`Host.CreateApplicationBuilder`), like `ScenarioHarness`: configuration from `appsettings.json`
and environment variables, logging to the console, typed `HttpClient`s. Arguments are read by hand
(`diagnose`, `--window <minutes>m`, or `--from <time> --to <time>`), as the harness does, so there's no command-line package.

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
  "Ollama": { "Endpoint": "http://localhost:11434" },
  "Grafana": { "BaseAddress": "http://localhost:3000" },
  "Investigator": { "Model": "qwen3.5:4b", "ContextLength": 32768, "MaxOutputTokens": 4096, "MaxToolCalls": 15 },
  "Answerer": { "Model": "qwen3.5:4b", "ContextLength": 32768, "MaxOutputTokens": 4096 }
}
```
Each agent (decision 9) has its own section, so the two can run different models. They share one
`OllamaApiClient` as the `IChatClient`, and each names its model on every request. Two different
models don't fit in 8 GB together, so Ollama would unload one to load the other between the two
calls; both start on the same model. Ollama is only named in `Agents/` (the client's registration
and the context-length option) and where `Program.cs` reports that it failed.

**The starting model is `qwen3.5:4b`**, for a GPU with 8 GB. It's the newest family in Ollama's
library at this size, tagged for tools and thinking, and 3.3-4.0 GB of weights. The budget that
decides it is weights plus context:
- A run needs about 32K tokens of context: about 4K of instructions and discovery lists, up to 15
  tool results of up to about 1,500 tokens each, and the model's own reasoning between calls.
- With 8 GB, a 4B model leaves about 4 GB for the context cache, which fits 32K. `qwen3.5:9b`
  (6.6-7.6 GB) would leave almost nothing, so Ollama would spill to system RAM and run several
  times slower. `qwen3:8b` (5.2 GB) is the older family's fallback, with room for a shorter context.
- The model now writes LogQL, PromQL and TraceQL, which favours the newest model that fits over an
  older, larger one only tuned for tool calls (such as `llama3-groq-tool-use:8b`, 8K context).

Task 1.3 tries `qwen3.5:4b` and `qwen3:8b` with the same sample and keeps the one that does
better. Comparing models properly is Phase 2.

`MaxOutputTokens` (4,096) limits what the model writes in one turn, its thinking included. Ollama sets
no limit by default, so a model that starts repeating itself would write until the request times out.
A turn cut off this way ends the investigation, or fails the answer; either way the run is saved.
A request to Ollama times out after 5 minutes, which a working model stays well inside.

`ContextLength` is sent on every request as Ollama's `num_ctx` option. Ollama's own default is much
shorter than a run needs, and when the conversation outgrows it Ollama drops the oldest messages
without saying so. The instructions would go first.

Ollama runs on the host, not in the AppHost, for two reasons. The GPU is far easier to reach from
a native install on Windows than from a container. And the model isn't part of the lab: restarting
the lab must not unload it.

### 4. Three tools, one per backend, each a thin query runner
| Tool | Arguments | Backend call, through Grafana's datasource proxy |
| --- | --- | --- |
| `query_logs` | `logql`, `start?`, `end?` | Loki `/loki/api/v1/query_range` with `limit=500`, `direction=backward` |
| `query_metrics` | `promql`, `start?`, `end?` | Prometheus `/api/v1/query_range`, step = range / 60, at least 15 s |
| `query_traces` | `traceql` or `traceId`, `start?`, `end?` | Tempo `/api/search?q=…&limit=20&spss=5`, or `/api/traces/<id>` |

`start` and `end` take either an ISO time or a relative form, such as `-20m`, measured from the
end of the incident window. Leaving both out means the incident window. The instructions give the
incident window and the baseline (the same length just before it) as absolute times, so a
comparison is two calls with different ranges. PromQL's own `offset` works too, since the query is
passed through unchanged. A range longer than 2 hours is refused with a message, which keeps a
single call from reading a whole day of logs.

The tool builds the URL itself: the datasource UID (`loki`, `prometheus`, `tempo`) and the API
path are fixed in code, and the model's text only ever becomes the `query` parameter, URL-encoded.
So, although Grafana runs with anonymous Admin, the agent can't reach its other APIs. Every
request is a GET.

Each tool is a method with `[Description]`s on it and its parameters, turned into an `AIFunction`
by `AIFunctionFactory.Create`. The descriptions carry a two-line reminder of the language (for
LogQL: "a stream selector in braces, then filters; for counts use `sum by (...)
(count_over_time({...}[5m]))`").

Why three tools rather than one `query(backend, text)`: a small model picks a tool by its name and
description more reliably than it fills a "which backend" argument, and each description can carry
its own syntax reminder.

### 5. Errors go back to the model as results
`FunctionInvokingChatClient` turns an exception thrown by a tool into a generic "the function
failed" message by default, which tells the model nothing it can fix. So the tools don't throw for
anything the model caused. They return text:

| What happened | What the tool returns |
| --- | --- |
| The backend rejected the query (Loki or Tempo 400, Prometheus `status: error`) | `Q4 QUERY ERROR from Loki: <the backend's message, verbatim>` then `Query: <the query>` |
| Accepted, nothing matched | `Q4 No data: the query is valid but matched nothing between 11:20:00 and 11:30:00.` |
| Took longer than 30 s | `Q4 TIMEOUT after 30 s: narrow the selector or the time range.` |
| Range too long, or start after end | `Q4 RANGE ERROR: …` with the allowed limits |
| Grafana or the backend unreachable, or 5xx | `Q4 BACKEND ERROR: Loki answered 502.` |

The backends' messages are good enough to act on: Loki's say `parse error at line 1, col 24:
syntax error: unexpected IDENTIFIER`, and Prometheus names the bad function or label. Task 1.2
records a few real ones. The run record marks each of these results with its kind, so the share of
rejected queries per model is countable in Phase 2.

Rejected queries count toward `MaxToolCalls` like any other call. A model that keeps sending the
same broken query ends the investigation at the limit, and the record shows it.

### 6. Shaping log results
Loki's response holds streams, each a label set and a list of `[timestamp, line]`. The tool:
1. merges them into one list, newest first;
2. folds lines with the same service, level and message template (`_OriginalFormat_`, which the
   .NET logger exports with every line; see the notes) into one entry with a count and the first
   and last time it was seen. A line without a template folds only with identical bodies;
3. prints at most 100 entries, each as time, service, level and the message, then the fields that
   vary between services' lines (structured metadata such as `trace_id` and the template's
   placeholders), each value cut to 200 characters;
4. ends with `500 lines read (limit reached: more matched; use count_over_time to count)` when Loki
   returned its full limit.

For each folded entry, the fields show their distinct values among the lines read, up to 3 with
their counts, so a flood of warnings about one entry shows that one ID. Folding uses the template
the logger recorded, not one the tool works out, and counting beyond the lines read is a metric
query the agent can write.

A LogQL metric query (`count_over_time`, `rate`, `sum by`) returns a matrix, which goes through the
series formatting in decision 7.

### 7. Shaping series results
For each series: its labels (minus `__name__` and labels that are the same on every series, which
are printed once in the header), then `min`, `max`, `mean`, `last`, and 12 values sampled at even
intervals across the range. Series are sorted by `max`, descending, then by labels. At most 20
are printed, with `N more series not shown` after. Numbers keep at most 5 decimals. `NaN`
(from `histogram_quantile` with no data) prints as `-`.

```
Q2 metrics  sum by (http_route, http_response_status_code) (rate(http_server_request_duration_seconds_count{service_name="ledger-api"}[1m]))
   11:20-11:30, step 15s, 3 series
http_route                    status  min   max   mean  last  values
/entries/{entryId:guid}/settle  404   0     276   259   271   0 180 262 270 268 271 266 273 270 269 276 271
/entries                      201     19.6  20.4  20.0  20.1  …
/entries/{entryId:guid}/settle  200   19.5  20.3  20.0  19.9  …
```

The 12 spaced values carry the shape (a rise, a sawtooth) without the tool having to name it.

### 8. Shaping trace results
- **Search.** Tempo returns, per trace, the root service and operation, start, duration, and up to
  `spss` matched spans with their attributes. Printed as one block per trace: trace ID, root,
  duration, then each matched span's service, operation, duration and status. At most 20 traces,
  ordered by duration, descending.
- **One trace.** Tempo's `/api/traces/<id>` returns OTLP JSON. The tool builds the tree from
  `parentSpanId` and prints it indented. Each span shows service, operation, duration and status,
  then its attributes, with values cut to 300 characters (enough for most `db.query.text`).
  Resource attributes (`process.*`, `host.*`, `telemetry.sdk.*`, `service.instance.id`) are left
  out. More than 3 consecutive siblings with the same operation collapse to the first, the last,
  and `… 7 more like this`.

The code has two steps, in separate folders. `Telemetry/Results/` reads each backend's JSON into
plain records (`LogLine`, `MetricSeries`, `FoundTrace`, `TraceSpan`). `Tools/Formatting/` turns those
records into text and never sees JSON, with one formatter per kind of result, each showing a sample
of its output in a comment. `TelemetryTools` only connects the two.

All three tools share one `OutputBuilder`, which:
- puts the call ID and the query on the first line;
- keeps a 6,000-character cap (about 1,500 tokens), adding rows in order until the next would pass
  it, then one line saying what was cut;
- formats numbers and times the same way everywhere.

Formatting is a pure function from the backend's JSON to text, so the same response always gives
the same output.

### 9. The agent: one investigation, then one structured answer
There are two agents, each defined in its own file under `Agents/`:
- `InvestigatorAgent` has the three tools from decision 4. Its client is wrapped in a
  function-invoking client, which runs the tool calls the model asks for, sends the results back
  and bounds the loop.
- `AnswererAgent` has no tools and gives the structured answer.

`AgentServices` registers them as keyed `AIAgent` services, and `DiagnosisRunner` receives both through
its constructor: it runs them and reads the answer, and doesn't know how they are built. MAF's
hosting package has its own registration helpers but is still a preview, so this is plain dependency
injection. The instructions depend on the run (its window and what discovery found), so
`DiagnosisRunner` sends them as the conversation's system message instead of fixing them in the agents.

A run is two calls:
1. `RunAsync` on the investigator: the task asks it to investigate the window, with tools.
   It ends when the model answers without a tool call, or at `MaxToolCalls`.
2. `RunAsync<Diagnosis>(...)` on the answerer, given the same instructions, the
   task, every message of the investigation and the request for the diagnosis (see the notes for
   why not `ChatToolMode.None`). MAF sends the JSON schema of `Diagnosis` as the response format, which
   OllamaSharp passes to Ollama's `format` field, and deserialises the answer.

Doing it in one call would require the model to use tools and constrained JSON in the same turn.
Ollama applies `format` to every turn, which can stop a small model from calling tools at all.
Task 4.1 checks this, and falls back to the two-call version.

The instructions say, in this order:
1. what the lab is: service names and how they call each other, no code details;
2. the incident window and the baseline, as absolute times;
3. what telemetry exists (decision 10);
4. a short guide to each query language, with one example of each kind of query the lab answers
   (a log filter, a count by field, a rate by label, a p95, a TraceQL duration search), written
   against healthy traffic, not against any fault;
5. how to investigate: start broad (rates, errors and latency for every service, against the
   baseline), then narrow with logs and traces, and check look-alikes before deciding;
6. the category list, one line each;
7. that every piece of evidence must cite a call ID and quote what it relies on.

```csharp
public sealed record Diagnosis(
    string Component, Category Category, string Mechanism,
    IReadOnlyList<Evidence> Evidence, int Confidence);
public sealed record Evidence(string CallId, string Quote, string Observation);
```

`Category` is an enum, so the schema lists its values and a category that isn't on the list fails
deserialisation. The schema also limits call IDs to the form Q3, quotes to 200 characters and
confidence to 0-100: in the first live run the model cited the framework's call IDs, quoted whole
results and answered 65. The run is then recorded as failed with the raw answer kept (spec: the model
answers outside the format).

### 10. Telling the agent what telemetry exists
A model that has never seen this lab will guess metric and field names. At the start of a run the
agent reads, through the same proxy:
- Loki's labels (`/loki/api/v1/labels`), and the structured-metadata fields seen in a sample of
  recent lines from each service (task 1.1 checks whether Loki's detected-fields API gives this
  directly);
- Prometheus's metric names (`/api/v1/label/__name__/values`), leaving out the runtime and
  process metrics that every service has (`process_*`, `dotnet_*`, `aspnetcore_*` diagnostics);
- Tempo's attribute names (`/api/v2/search/tags`).

These go into the instructions as compact lists, capped at 3,000 characters together. They are
read from whatever the lab holds, so they name nothing about a particular fault. They could change
when a fault adds a new log line, which is also true for a human looking at the same lab.

### 11. The category list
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

### 12. The run record, and the invented-evidence check
The tools write each call (its ID, tool, query, range, the kind of result from decision 5, the
exact text returned, how long it took) into a
`RunRecorder`, which is registered as a singleton and created once per run. So the record doesn't
depend on MAF's internals. Token counts come from `AgentResponse.Usage` of both calls.

At the end, each piece of evidence is checked: its `CallId` must be a call of this run, and its
`Quote` must appear in that call's output, line by line, compared after collapsing whitespace and
ignoring case. (Line by line because the model skips lines when it quotes a table.) Anything that fails is listed under `inventedEvidence` with the reason (no such call, or
quote not found). A quote is what makes this mechanical: with free-form queries there are no
fixed row IDs to cite, and "Q3" alone would let the model attach any claim to any call.

Output, in `artifacts/runs/<yyyyMMdd-HHmmss>/` under this repo (already ignored by git, and outside
the workspace): `diagnosis.json`, `run.json` (model, window, tool calls, usage, duration, invented
evidence, any failure), and the raw model answer if it failed to parse. The console prints the
diagnosis and the folder.

### 13. What this means for Phase 2 replay
`openspec/config.yaml` planned replay "through the same ITelemetrySource interface used live": a
recording of the answers to a fixed set of questions. With agent-written queries the questions
aren't known in advance, so a recording of answers can't serve a run that asks something new.

What can be replayed is the data. The plan this change leaves room for:
- **Record:** after a scenario has run, stop the otel-lgtm container and save its data directory
  (Loki's chunks, Prometheus's TSDB, Tempo's blocks), with `manifest.json` holding the incident
  window's absolute times.
- **Replay:** start an otel-lgtm container of the same pinned version on that saved data, with
  nothing sending to it, and point the agent's `Grafana:BaseAddress` at it with the recorded
  window. The tools don't change: they still send the agent's queries to real backends.

The tools need only two things for this to work, and both are part of this change: the Grafana
address comes from configuration, and the incident window can be given as absolute times
(`diagnose --from <time> --to <time>` alongside `--window`). Whether the three backends start
cleanly on copied data, and how old data ages out (Loki and Prometheus retention), is Phase 2's to
confirm. The `config.yaml` line is reworded to "replayed by restoring the recorded telemetry
backends and running the same tools against them".

Losing the fixed interface costs one thing: a replayed run now needs Docker and a few seconds to
start the backends, where the fixed questions could have been answered from JSON files.

### 14. No telemetry from the agent
The agent doesn't reference `IncidentHero.ServiceDefaults` and registers no OpenTelemetry
exporter, so there's nothing to keep out of the lab's collector. Its logs go to the console. MAF
and `Microsoft.Extensions.AI` can emit OpenTelemetry for agent runs. Sending that to a separate
backend is worth doing in Phase 2 for latency analysis, and is left out here.

### 15. Failing plainly when Ollama or Grafana isn't there
There is no separate check up front. Discovery is the first thing that needs the lab: if its first
call fails, the run stops there, naming Grafana's address. If Ollama can't be reached or doesn't have
the model, at the start or halfway through, the run stops with Ollama's address and its message. Both
exit with code 1 and save nothing.

### 16. Tests
`tests/IncidentHero.Agent.Tests` (xUnit v3, like the others):
- **Formatting**, from saved backend responses (small JSON files in the test project, recorded
  from the dev lab under normal load in task 1.1, so they hold no fault): folding identical log
  lines, the "limit reached" line, series statistics and spaced values, `NaN`, trace trees with
  collapsed siblings, the cap and its "cut" line, and that the same response gives identical text.
- **Errors**, from fake HTTP responses: each row of decision 5's table gives its message, and none
  throws.
- **The agent loop**, with a scripted fake `IChatClient` that asks for a tool call and then
  answers with a diagnosis with one quote that is in the cited call's output, one that isn't, and
  one citing a call that doesn't exist. It checks the run record, the
  invented-evidence list and the failed-format path. No model needed.
- **The tools against the lab**, in a class using the Aspire testing host, like the integration
  tests: post a payment, then run one LogQL, one PromQL and one TraceQL query and get data back.
  Broken queries are left to the unit tests, from recorded responses: how the backends
  judge a query is theirs to test. It needs Docker, not Ollama.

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
- **Grafana's datasource proxy.** `/api/datasources/proxy/uid/<uid>/<path>` forwards a request to
  that datasource's backend and returns its answer unchanged, status code included. So a Loki 400
  reaches the tool as a 400 with Loki's own message.
- **LogQL, in two kinds.** A log query (`{selector} | filters`) returns lines, and Loki caps them
  at `limit`. A metric query (`count_over_time(...)`, `rate(...)`, wrapped in `sum by`) is counted
  inside Loki and returns series, however many lines it reads. Telling the agent this is what makes
  190,000 lines a minute workable.
- **Tempo search.** `/api/search?q=<TraceQL>` returns matching trace IDs with a few spans each.
  `/api/traces/<id>` returns the full trace as OTLP JSON, which the tool walks into a tree by
  `parentSpanId`.

## Risks / Trade-offs
- **Small models write broken queries.** This is the main cost of letting the agent write them.
  The backend's error goes back to the model (decision 5), the instructions carry examples and the
  real names (decisions 9 and 10), and the run record counts rejected queries so Phase 2 can
  measure it per model. If the rate is too high, a later change can add helper tools beside these
  without removing them.
- **A query can be expensive.** A log query over a large range on the busiest scenario can make
  Loki work hard. The 30 s timeout, the 2 hour range limit and Loki's own line limit bound it.
- **Small models may ignore the tools, loop on one, or stop early.** `MaxToolCalls` bounds the
  loop, and the run record shows what happened.
- **Folding sees only the lines read.** With a 500-line limit, counts in a folded entry are counts
  among those lines, not in the window. The output says so, and the "limit reached" line points
  the agent at `count_over_time`.
- **The window is fixed by the operator.** Too short a window and the baseline is also inside the
  incident. Phase 2's `alert.json` gives a real start time. For now the Check waits about 5 minutes
  after the trigger and uses a 10 minute window, so the baseline is mostly healthy.
- **Replay needs the backends** (decision 13), and it's unproven that they start on copied data.
  Phase 2 checks that first.
- **The model can't run in this repo's CI or in a cloud container without a GPU.** The Check runs
  on the author's machine.

## Migration Plan
None: a new project, a new test project, one excluded path and two reworded `config.yaml` lines. Removing the change means
deleting the two projects and the line.

## Open Questions
- The GPU's memory is believed to be 8 GB, not confirmed. Task 1.3 records the real figure, and
  the model choice in decision 3 is revisited if it differs.
