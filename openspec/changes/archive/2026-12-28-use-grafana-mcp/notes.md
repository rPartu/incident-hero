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
traces.

## Second run on the same window, with that advice (2026-12-28)

The same answer: **payments-api, `dependency-failing`**, this time with a confidence of 0. It took 153 s, with 206,788
tokens in and 5,814 out for the investigation. 15 queries ran, of which 3 failed, and 8 more were refused past the limit.
The largest output was 5,407 characters.

- **No log lines were read with "instant" any more**, and it used the filter by level.
- **The three failures were new ones:** the metric tool's `startTime` and `endTime` given to the log tool, which calls
  them `startRfc3339` and `endRfc3339`; a count without `sum by`, which made more than 500 series; and `|=~`.
- **It still left out `| drop exception_stacktrace`**, and asked for the "full" format, so one result held a
  single log line.
- **Again no trace and no latency.** It asked for traces only after the limit.
- **All 3 quotes were flagged.** They reword real results.

One run each way doesn't show whether the advice helped. The instructions aren't tuned further on this one
scenario: Phase 2 compares versions on the whole golden test set, with several runs each.

## Healthy lab (2026-12-28, `--window 5m`)

The Check passes: the run finished with a diagnosis in 152 s, `run.json` shows calls to the MCP server's tools, and
the largest output was 6,098 characters (the 6,000 cap, plus the call ID and the note that it was cut). 15 queries
ran, of which 4 failed, and 2 more were refused past the limit. The investigation took 206,972 tokens in and 5,115 out.

Nothing was wrong with the lab, and the answer was **payments-api, `dependency-slow`, with a confidence of 0**.

- **It made an incident out of one p95 point:** 80 ms, between points of about 24 ms. All requests succeeded, no
  error was logged, and no trace had an error.
- **It claimed things no query showed:** a baseline p95 it never asked for, and traces over 500 ms when those it got took
  about 20-30 ms. All 3 quotes were flagged.
- **It gave the log tool `startTime` and `endTime` again**, as in the second run: 3 of the 7 failures in those two runs.
  This is the first thing to try when Phase 2 compares versions.
