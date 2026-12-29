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

### Second run (same lab, commit db0a705): right answer, every quote flagged, no correction

**`none`, `no-fault`** again, this time with 7 pieces of evidence. It took 276 s: 15 queries ran, 5 of which
failed, and 2 more were refused. The investigation took 136,133 tokens in and 4,930 out, the answer 10,030
in and 991 out. `diagnosis.json` has no confidence, and `run.json` has the first check and the correction.

- **All 7 quotes were flagged, rightly.** The model shortened the JSON instead of copying a piece of it: 4
  quotes have `...` in the middle, 2 of them with "~20 req/s all 200s" written in, and 3 leave fields out
  without a sign. Its summary of the investigation already had the shortened versions.
- **Two also cite the wrong call.** The line count quoted for Q5 is Q6's, and the one for Q6 is Q8's.
- **The correction wasn't used, so 7 were still flagged after it.** It took 4,832 tokens in and 4,096 out,
  which is the output limit, and the reply had no text. The limit includes the model's thinking, so it most
  likely spent all of it thinking. The first answer was kept, as designed.
- **It said latency hadn't changed, again without asking for it.** No query was about latency.
- **"All services reported healthy" isn't what Q14 and Q15 show:** they cover only the telemetry collector and
  RabbitMQ, not the three services.
- **The 5 failures:** 2 gave the log tool `startTime` and `endTime`, and 3 were counts without a range.

After it, the correction runs without the model's thinking, and the quote rule asks for a short piece with
nothing left out. All 108 tests pass with both. The first try of the agent's 5 lab tests failed while
their test lab was starting, with a broken connection; they passed when run again on the same build.

### Third run (same lab, commit 17edb66): failed, `settlement-worker` with `no-fault`

The mechanism says "settlement-worker has no observable issues in telemetry compared to baseline", so the
model found no fault but still named a component, and the run was recorded as failed. It took 140 s: 15
queries ran, 4 of which failed, and 4 more were refused. The investigation took 168,494 tokens in and 4,049
out, the answer 10,661 in and 869 out.

- **The correction wasn't tried:** the run fails on the pairing before its quotes are checked.
- **Checked by hand, with the same rule, 2 of its 4 quotes are exact** (Q13 and Q15), against 0 of 7 in the
  second run. Of the other two, Q7 cites a query that failed, and Q10 leaves a label out.
- **It didn't get to latency:** it asked for p95 for the first time (Q18), but its 15 queries were used up.
- **The 4 failures:** 3 put a label filter after `sum by (...)`, and 1 gave the log tool `startTime` and `endTime`.
