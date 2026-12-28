# Notes

## Check, provider-timeouts (2026-12-28, `--window 10m`, `qwen3.5:4b`, RTX 2080 Max-Q)

The run finished with a diagnosis: **payments-api, the right component, and `dependency-failing`, the wrong
category** (the answer is `resilience-misconfigured`), with a confidence of 90. This is the same answer as the second
run with our own Grafana client.

| | This run | Runs with our own client |
| --- | --- | --- |
| Duration | 187 s | 173 s, 108 s |
| Queries that ran | 15, of which 5 failed | 15, of which 2 and 1 failed |
| Calls refused past the limit | 9 | 2 in the second run |
| Tokens, investigation | 244,193 in, 6,601 out | 79,000 in, 4,249 out in the second run |
| Largest tool output | 6,093 characters (the cap, plus its note) | 3,881, 3,036 characters |
| Flagged evidence | 1 of 1: two real fragments joined by "..." | 1 of 3, 3 of 5 |

- **All five failures were log queries.** Two read log lines with queryType "instant", which only works for counts; the
  model had copied it from the counting example. Three made up LogQL syntax (`|*|`, and a label filter without `|`).
- **Stack traces filled the two results that had log lines.** The model left out `| drop exception_stacktrace`, so each result was cut
  inside the first line's stack trace.
- **It never looked at a trace or at latency.** The failed queries used up the limit first. The slow payments
  were what it needed to tell a bad timeout from a failing provider.
- **There was no baseline.** Request metrics start at 21:50, inside the incident window, and the baseline
  query came back empty. The findings still describe a healthy baseline "at ~9.7-16.5 req/s", which no query showed.

After this run the instructions say when to use "range", show a filter by level, and say why to drop the stack
traces. The effect on the model isn't measured yet.
