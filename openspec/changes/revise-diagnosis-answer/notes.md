# Notes

## What a tool result looks like (2026-12-29)

Captured from a test lab, with the agent's default arguments:

| Tool | Characters | Lines after the call ID |
| --- | --- | --- |
| `query_prometheus` | 1,024 | 1 |
| `list_prometheus_metric_names` | 198 | 1 |
| `query_loki_logs` | 5,677 | 1 |
| `search_tempo_traces` | 1,547 | 1 |
| `get_tempo_trace` | 6,092 (cut at the cap) | 1, plus the note that it was cut |

All of it is compact JSON, which is why a quote is a piece of a line and not a whole line.

## 3.1 Build and tests (2026-12-29, commit 9a30eb6)

The build has no warnings and `dotnet format --verify-no-changes` is clean. All 108 tests pass: harness 36,
agent 53 (5 of them against a test lab), integration 15 and scenario regression 4. The model's replies in the
agent's tests are scripted.

## 3.1 Live run on the healthy lab

Not done yet: it needs the machine with the GPU.
