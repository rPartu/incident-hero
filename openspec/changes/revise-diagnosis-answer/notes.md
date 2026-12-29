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

### First run (`--window 5m`, `qwen3.5:4b`, commit 62cb546): right answer, no evidence

**`none`, `no-fault`**, which is right, but with an empty evidence list, so the run was recorded as failed.
It took 252 s: 15 queries ran, 8 of which failed, and 13 more were refused. The investigation took 216,767
tokens in and 7,664 out, the answer 10,784 in and 528 out.

- **There was evidence to quote.** Q5 and Q6 show every route answering 200 or 201 at 20 a second in the
  baseline and in the window, and five log searches found no errors or warnings.
- **It said latency was stable and never asked for it.** No query was about latency, and no trace was
  searched. A slow lab could have got the same answer. The citation check can't see this: it checks quotes, not the mechanism.
- **The investigation ended without a summary** (`findings` is empty), after 13 refused calls.
- **The 8 failures:** 4 put a label filter after the closing bracket of `sum by (...)`, which the instructions
  warn about; 3 gave the log tool `startTime` and `endTime`, as in earlier runs; 1 made up LogQL syntax.

After it, the schema asks for at least one piece of evidence, and the instructions say what shows a healthy system.
