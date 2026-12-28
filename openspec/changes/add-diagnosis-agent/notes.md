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

Not done here: it needs Ollama and the GPU on Roger's machine.
