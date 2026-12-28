# Notes

## 1.1 What the backends return (dev lab, steady load, 2026-12-28)

All calls go through `http://localhost:3000/api/datasources/proxy/uid/<uid>/...`. Saved, shortened,
as fixtures in `tests/IncidentHero.Agent.Tests/Fixtures/`.

**Loki** (`/loki/api/v1/query_range`)
- Stream labels are only `service_name` and `service_instance_id` (`/loki/api/v1/labels`).
- Everything else is structured metadata, and the response merges it into each stream's label set:
  `detected_level`, `severity_text`, `scope_name` (the logger category), `trace_id`, `span_id`, the
  message's placeholders by name (`EntryId`, `AccountId`, `DeliveryTag`, `Redelivered`, ...), and
  **the message template as `_OriginalFormat_`** (for example
  `Entry {EntryId} recorded: {AmountMinor} {Currency} for account {AccountId}`).
- So nearly every line is its own stream (20 lines came back as 20 streams), and folding "identical
  bodies" would fold almost nothing. Decision 6 is changed to fold by service, level and
  `_OriginalFormat_` when it is present, and by identical body otherwise. That is still the data's
  own grouping, not a guess.
- Noise fields on every line, left out of the output: `flags`, `observed_timestamp`,
  `severity_number`, `telemetry_sdk_*`, `service_instance_id`, `span_id`, and the duplicates ASP.NET
  Core's scopes add (`SpanId`, `TraceId`, `ParentId`, `ConnectionId`, `RequestId`).
- `/loki/api/v1/detected_fields?query=...` exists in this Loki and lists fields with their type and
  cardinality. Discovery uses it.
- A metric query (`sum by (detected_level) (count_over_time({service_name="ledger-api"}[1m]))`)
  returns `resultType: matrix`, the same shape as Prometheus.
- Responses carry a large `stats` object; the tools ignore it.

**Prometheus** (`/api/v1/query_range`, `/api/v1/label/__name__/values`)
- 126 metric names. After leaving out `otelcol_*`, `promhttp_*`, `scrape_*`, `target_info`, `up`
  and folding histogram `_bucket/_count/_sum` into one name, the list fits well under the cap.
- Label names as in the runbooks: `service_name`, `http_route`, `http_response_status_code`,
  `server_address`, `server_port`, `queue`.

**Tempo** (`/api/search`, `/api/traces/<id>`, `/api/v2/search/tags`)
- Search returns `traceID`, `rootServiceName`, `rootTraceName`, `startTimeUnixNano`, `durationMs`,
  and `spanSet.spans` (span ID, start, `durationNanos`, and only the attributes the query named).
  Matched spans carry no name unless the query selects it.
- **Search drops leading zeros from trace IDs** (31 hex characters came back). Both forms work in
  `/api/traces/<id>`, but a log line's `trace_id` has 32, so the tool pads IDs to 32 before printing,
  or a citation copied from one result wouldn't match the other.
- A full trace is `{"batches":[{"resource":..., "scopeSpans":[{"spans":[...]}]}]}` with span and
  parent IDs in **base64**, kind as `SPAN_KIND_CLIENT`, and `status: {}` when unset.
- Tags (`/api/v2/search/tags`) come in scopes: `span` (30, such as `http.route`, `db.query.text`,
  `messaging.destination.name`), `resource` and `intrinsic`.

## 1.2 Errors

| Query | Status | Body |
| --- | --- | --- |
| LogQL syntax error | 400 | `parse error at line 0, col 28: syntax error: unexpected \|=, expecting } or ,` (plain text) |
| LogQL `{}` | 400 | `parse error : queries require at least one regexp or equality matcher that does not have an empty-compatible value. ...` |
| PromQL unknown function | 400 | `{"status":"error","errorType":"bad_data","error":"invalid parameter \"query\": 1:1: parse error: unknown function with name \"ratee\""}` |
| TraceQL syntax error | 400 | `invalid TraceQL query: parse error at line 1, col 20: syntax error: unexpected }` (plain text) |
| Unknown trace ID | 404 | empty |
| Empty results | 200 | `result: []` (Loki, Prometheus), `traces: []` (Tempo) |

Each maps to one row of decision 5's table; the 404 for a trace ID is reported as "no data".
A log query over 2 hours with no filter took 0.5 s on the dev lab at steady load, so the 30 s limit
stands; it is there for the busiest scenarios.

## 1.3 Model sample

The live runs below replaced the sample for `qwen3.5:4b`, since they use the same calls: tools, then a
structured answer. On Roger's machine (RTX 2080 Max-Q, 8 GB) it takes 4.1 GB with a 32,768-token context, 100% on the GPU, and writes about 46 tokens
a second.

`qwen3:8b` wasn't tried. By calculation, not measurement, its weights (5.2 GB) and context cache (about 150 KB a
token) need about 10 GB at 32K and 7.6 GB at 16K, before Windows takes its share, so it would spill to the CPU. A shorter
context doesn't fit a run: the answer's prompt alone was 13,700 tokens.

## Implementation notes (2026-12-28, cloud container, no model)

- **The second call uses a second agent, not `ChatToolMode.None`.** Decision 9 planned to switch
  tools off for the answer. Whether OllamaSharp stops sending the tool list when the mode is None
  isn't documented, and a model that still sees tools can still call them. So the answer comes from
  an agent with the same instructions and no tools, given the task, every message of the
  investigation (tool calls and results included) and the request for the diagnosis.
- **The agents are defined in `Agents/` and injected** (Roger's review of PR 23). `DiagnosisRunner` used
  to build both itself; now it receives them, and each has its own section in `appsettings.json`.
  `run.json` names both models under `models`.
- **Reading JSON and writing text are separate** (Roger's review of PR 23: the tools were hard to
  follow). The rewrite gave exactly the same text for 20 sample queries: the recorded fixtures, floods
  of logs, many series, a 210-span trace, and every kind of failure.
- **The step only matters for metric queries**, so it isn't printed in the range line; series
  results say how many points each series has.
- **Trace trees leave out connection-level span attributes** (`network.*`, `client.*`,
  `db.npgsql.*`, `messaging.message.*`, `url.scheme`, `http.request.method`): on a healthy payment
  they doubled the tree's size and said nothing about the operation. Searches can still filter on
  them, and discovery still lists them.
- **Values are put on one line.** SQL in `db.query.text` and exception messages carry newlines,
  which broke the tree's indentation.
- **Discovery leaves out .NET runtime metrics** (`dotnet_*`, `kestrel_*`, `dns_*`,
  `aspnetcore_memory_pool_*`) as well as the collector's own, to stay under its cap with the trace
  attributes included. They can still be queried by name.
- **Tools refuse past `MaxToolCalls`** with a "LIMIT" result, and the function-invoking client stops
  2 iterations later, so a model that ignores the limit still stops.
- On the dev lab at steady load: discovery about 2,900 characters; a p95-by-service query 500
  characters; 500 settlement-worker log lines folded to 6 messages, 4,400 characters; a 13-span
  payment trace 5,400 characters before the attribute trimming above.

## 5.1 First live run (2026-12-28, Roger's machine, healthy lab, `--window 5m`)

`qwen3.5:4b` at a 32,768-token context took 4.1 GB, 100% on the GPU. The run finished in 130 s with a
diagnosis in the right format. The lab was healthy, so the diagnosis itself (payments-api,
dependency-slow) means nothing. What it showed:
- **Both citations were flagged as invented, because of the IDs.** The model cited the framework's call
  IDs (`call_omgjfpes`), which it also sees, instead of ours. It also quoted a whole result, and gave
  a confidence of 65 where 0 to 1 was asked. The answer's schema now rules out all three.
- **20 calls against a limit of 15.** The last 5 were refused, as designed, but the summary counted
  them as queries. It now counts them apart.
- **A mistyped metric name read as missing data.** The model asked for
  `http_server_request_duration_bucket` (without `_seconds`), got "no data", and concluded the baseline
  had no telemetry. "No data" now also says to check the names.
- **It read a request rate of 15 per second as a latency of 15 ms.** Not addressed; to watch in the Check.

## 5.1 Second live run (2026-12-28, healthy lab, `--window 5m`, after the fixes above)

224 s, 15 queries (1 rejected) and 6 more refused past the limit; the largest output was 5,554
characters. The call IDs now have the right form. What it showed:
- **2 of the 3 flagged quotes were real.** The model left out a line in the middle of a table, and the
  check wanted one unbroken piece of text. It now checks line by line. The third was rightly flagged:
  the text is from Q11, but the model cited Q10.
- **It misread the trace that mattered.** Q8 found payments of 0.6 to 1.2 s, in bursts at 17:15:22 and
  17:16:13. In the one it opened (Q11), the ledger-api INSERT took 1,050 ms of the 1,168 ms, but the
  findings say the database calls took 1 to 2 ms. Not addressed; to watch in the Check.
- **The baseline was the lab starting up.** Payments climbed from 0.2 to 20 per second through it, and
  the database p95 was 160 ms on average against 5 ms after. The model took that for a sign of trouble. The lab has to
  be running for longer than the window and the baseline together.
- **4 of the 15 queries looked for errors or warnings one service at a time**, although one query can cover all.

## 7.1 First try (2026-12-28, provider-timeouts): Ollama stalled

The agent showed "Investigating..." and nothing else for minutes. `ollama ps` showed the model fully on
the GPU. Ollama's log showed that it read a 4,885-token prompt at 19:23:16 and had generated
nothing by 19:28; the request before it had slowed from 41 to 8 tokens a second. The next
run got no answer within 5 minutes. The cause was a game running on the same GPU: with it, the model wrote 19
tokens a second and read its prompt at 3; without it, 46 and 63 (a 12-token test prompt).
The stopped run saved nothing. Since then a run prints each query as it runs, is saved however it ends,
limits each model turn to 4,096 tokens, and gives up on a request to Ollama after 5 minutes.

## 7.1 The Check (2026-12-28, provider-timeouts, `--from 17:56Z --to 18:11Z`)

The lab ran for about 20 minutes before the prompt to trigger, and the fixed range starts before that prompt, so
the baseline is healthy. The diagnosis: **payments-api / `dependency-slow`, 95% sure. The component matches the
intent and the category doesn't** (`resilience-misconfigured`). One run isn't a result; accuracy is Phase 2.

| | |
| --- | --- |
| Duration | 173 s |
| Queries | 15 (2 rejected), and 2 more refused past the limit |
| Tokens, investigation | 173,240 in (summed over its turns), 5,454 out |
| Tokens, answer | 13,689 in, 548 out |
| Largest tool output | 3,881 characters |
| Flagged evidence | 1 of 3: the quote is from Q5, and the model cited Q13 |

- **It saw the cause and called it normal.** It quotes the 10 s timeout, the retries and the breaker, then says that
  payments-api "was functioning correctly". It never asked whether waiting 10 s, twice, was reasonable.
- **It never got a p95.** Two queries left `le` out of the `sum by`, which gives no data, and two put a label
  filter after the closing bracket, which is rejected. The instructions now explain both.
- **A search for `{status = error}` didn't say which service each span was**, because Tempo only returns the
  attributes a query mentions. The instructions now show `| select(resource.service.name, name)`, tested
  against the lab's Grafana image.

## 7.1 A second run on the same window (2026-12-28, with the new query tips)

Again **payments-api, and again the wrong category: `dependency-failing`, with a confidence of 0**. It took 108 s:
15 queries (1 rejected) and 2 more refused past the limit; 79,000 tokens in and 4,249 out for the investigation, 10,189 in and 721 out for
the answer; the largest output was 3,036 characters.

- **The p95 queries worked this time.** It found the provider calls' p95 going from about 10 ms to 10,000 ms.
- **It said the provider was failing or unreachable**, which no query showed.
- **3 of 5 quotes were flagged, though their numbers are real.** The model reworded them: it joined a table's
  header with its values ("min 9.33206 max 10000"), or put two lines in one sentence.
- **A trace search hid the slow payments.** It asked for spans over 500 ms and got 20 traces of up to 2 s, although
  payments of 20 s existed. At its limit Tempo doesn't return the longest matches, and our text said
  "longest first". It now says that slower ones may be missing.

For Phase 2: the category is the weak point (0 of 2), and the confidence means little (95, then 0).

`reset` then removed the workspace and the lab's ledger data.

## Checks run here

- `dotnet build` (no warnings), `dotnet format --verify-no-changes`, and `dotnet test` for all four
  projects: 117 passed, including the agent's 3 lab tests against an Aspire test lab.
- `diagnose` with no lab exits 1 naming `http://localhost:3000/`; with the lab up and no Ollama it
  exits 1 naming `http://localhost:11434/`. Bad arguments print usage and exit 1. The "model not
  pulled" message needs Ollama, so it is untested.
- With the agent's exclusion line removed from `Workspace.cs`, the leak tests fail for every
  scenario, naming `src/IncidentHero.Agent/...` and the solution entry. A provider-timeouts
  workspace has no agent folder or project and builds with no warnings.
