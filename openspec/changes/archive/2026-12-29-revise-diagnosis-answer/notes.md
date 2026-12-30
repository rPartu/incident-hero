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

After it, a `no-fault` answer is saved with the component `none`. Build, format and all 108 tests pass on
commit 9f41bfe, which is the version the next three runs used.

### Three runs in a row (same lab, commit 9f41bfe)

| Run | Answer | Queries: ran / failed / refused | Flagged, first check | Flagged after | Correction tokens, in / out | Run time |
| --- | --- | --- | --- | --- | --- | --- |
| 4 | `none`, `no-fault` | 15 / 2 / 3 | 5 of 5 | 5 of 5 | 3,799 / 421 | 186 s |
| 5 | `none`, `no-fault` | 15 / 11 / 11 | 4 of 4 | 2 of 4 | 2,837 / 366 | 194 s |
| 6 | `payments-api`, `dependency-failing` | 15 / 1 / 9 | 4 of 4 | 4 of 4 | 5,445 / 419 | 229 s |

- **The correction now returns evidence every time,** in about 400 tokens out, against 4,096 and nothing before.
- **It fixed no quote that matters.** The two it "fixed" in run 5 quote "LIMIT: this run's 15 queries are used
  up" from two refused queries, as evidence that there were no slow or failed traces. The check only looks for
  the text, so it accepts them.
- **7 of the 11 still flagged are exact except for the end:** the model adds closing brackets, quotes or
  `...` after the copied text, as if to finish the JSON. The other 4 change the middle: 2 reorder or drop
  fields, and 2 drop the quotes around the figures (one of them also shortens a figure).
- **Run 4 is the first to compare latency** in the window and the baseline before answering.
- **Run 6 is wrong, but not from nothing.** p95 latency of payments-api did rise, from 25 ms to 376 ms, in the
  last minute of its window, and ledger-api's from 10 ms to 44 ms. The cause isn't known; no fault was
  applied. The errors and retries in its mechanism are made up: its log searches found no errors.

### The recorded runs, checked again with the final quote check

The check now ignores what the model adds after a copied piece, and flags evidence from calls without a
result. The model didn't run again: this is the same evidence, with the old and the new check.

| Run | Flagged, first check: old, new | Flagged in the saved evidence: old, new |
| --- | --- | --- |
| 2 | 7, 7 of 7 | 7, 7 of 7 (the correction had failed) |
| 4 | 5, 3 of 5 | 5, 2 of 5 |
| 5 | 4, 4 of 4 | 2, 4 of 4 |
| 6 | 4, 2 of 4 | 4, 0 of 4 |

For runs 4 to 6 that is 9 of 13 on the first check and 6 of 13 after the correction. Run 3 had no saved
diagnosis; 2 of the 4 quotes in its answer are flagged, as by hand. Run 6 shows the limit of the check:
all its saved quotes are real, and its answer is still wrong.

Build, format and all 123 tests pass: harness 36, agent 68, integration 15, scenario regression 4.

## Verification (2026-12-29)

No critical findings; 2 warnings and 4 suggestions, all fixed in commit 9447110. The recorded runs give the
same counts with the fixed check, and all 131 tests pass: harness 36, agent 76, integration 15, scenario
regression 4. No live run was made after the fixes.

## The correction removed (2026-12-30)

Reviewed on the pull request and removed: it couldn't raise the score, and with the final check it fixed 3 of
the 9 quotes flagged in runs 4 to 6 (decision 4). The quoting rule now also asks for one field and its value,
not a whole object, and says never to cite a call that answered ERROR or LIMIT. No live run has been made with
the new wording.

Build, format and all 123 tests pass: harness 36, agent 68, integration 15, scenario regression 4. The five
agent tests against a real lab failed the first time, with a broken connection to Grafana's MCP server, as
once before, and passed when run again on the same build. Their setup only waits for the server's container to
be running, not for the server to accept connections. Fixed next: the container has a health check on
`/healthz`, and the setup waits until it is healthy. The lab tests then passed three times in a row.

## Closing punctuation flagged again (2026-12-30)

Also from the review: the check no longer ignores brackets, quotes or `...` that the model adds after a copied
piece. The quoting rule tells the model not to add them. On the recorded runs, whose prompt didn't say so, that
flags 13 of 13 quotes in runs 4 to 6 instead of 9; runs 2 and 3 don't change. No live run has been made with
the new wording. Build, format
and all 113 tests pass: harness 36, agent 58, integration 15, scenario regression 4.

## Three runs with the final prompt and check (2026-12-30, commit bca9481)

`diagnose --window 5m` three times on a healthy lab, with `qwen3.5:4b` for both agents.

| Run | Answer | Queries: ran / failed / refused | Flagged | Run time |
| --- | --- | --- | --- | --- |
| 7 | `none`, `no-fault` | 15 / 4 / 3 | 2 of 6 | 118 s |
| 8 | `none`, `no-fault` (named payments-api) | 15 / 6 / 6 | 5 of 5 | 159 s |
| 9 | `none`, `no-fault` | 15 / 5 / 9 | 5 of 6 | 161 s |

- **All three answers are right, and none would pass "no invented evidence".** 12 of 17 quotes are flagged,
  against 13 of 13 in runs 4 to 6 with the same check.
- **9 of the 12 break the rule of one field and its value:** 3 copy a whole object and end it themselves, 2 leave
  labels out, 2 reorder fields, and 2 join text with `...`. The other 3 are a real figure from another call, one
  of them cited to a query that failed.
- **Ignoring closing punctuation would have saved 2 of the 12.**
- **All three say that latency was stable, and none measured it.** Run 7 left `le` out of its p95 queries, which
  returned nothing; run 8 asked after its queries were used up; run 9 didn't ask. The answers are right
  because the lab was healthy. The same investigation could miss a fault that only shows in latency.

## Two runs on provider-timeouts (2026-12-30, commit 4d6a5e2)

`diagnose --window 5m` twice, started at 14:46 and 14:50 UTC, with the fault triggered at about 14:36.

| Run | Answer | Flagged | |
| --- | --- | --- | --- |
| 10 | `payments-api`, `dependency-failing` | 1 of 1 | Right component, wrong category, as in the earlier runs |
| 11 | `none`, `no-fault` | 5 of 8 | Wrong: most payments were failing |

- **The baselines weren't healthy.** The fault was already on for all of run 11's baseline and nearly all of run
  10's. With a 5-minute window, the agent has to run within about 5 minutes of the trigger.
- **The prompt made run 11 worse.** It saw the 502s, the 10 s p95 and the open circuit breaker, and called them
  expected because the baseline had them too. `no-fault` was defined as no difference from the baseline.

So `no-fault` now means a healthy system, and failures that the baseline shows too are still a fault. Only the
prompt and its descriptions changed. No live run has been made with this wording.

## Two more runs on provider-timeouts (2026-12-30, commit f9130f1)

Run 12, with the first new wording and the fault in both periods, answered `none`, `no-fault` again, with 5 of 5
quotes flagged. It had measured the 502s and the 10 s p95, and gave as its reason that nothing had changed since
the baseline. It used up its queries and wrote no findings, so only the answer request was left to correct it.

Run 13, with the same wording, answered `payments-api`, `dependency-failing`: the right component and the wrong
category, with 5 of 6 quotes flagged, 3 of them cited to refused queries. So that wording got the component
right in 1 of 2 runs.

The instructions now judge the window on its own first, and use the baseline only to see when a problem started.
The answer request says the same. No live run has been made with this wording.

## Three runs on provider-timeouts with the final wording (2026-12-30, commit d673d79)

The fault was on in both periods, as in runs 11 to 13.

| Run | Answer | Flagged |
| --- | --- | --- |
| 14 | `payments-api`, `resilience-misconfigured`: both right | 4 of 5 |
| 15 | `payments-api`, `dependency-failing`: right component, wrong category | 0 of 2 |
| 16 | No answer; the investigator's findings named `payments-api`, `dependency-failing` | - |

- **None answered `no-fault`**, against 2 of the 3 runs before with the fault in both periods (11 to 13). Run 15
  says outright that the fault existed before the window.
- **Run 14 is the first with the right category, but part of its reasoning is wrong:** its findings say that the
  baseline had no timeouts. It had them; the query was cut to 10 lines that didn't show one.
- **Run 16's analyst wrote 4,096 tokens, the output limit, and no text.** The limit includes the model's
  thinking, so it most likely spent all of it thinking, as the old correction once did. The run was recorded as
  failed, as designed.

## Two runs on a healthy lab with the final wording (2026-12-30, same prompts as d673d79)

| Run | Answer | Queries: ran / failed / refused | Flagged |
| --- | --- | --- | --- |
| 17 | `none`, `no-fault` | 15 / 5 / 2 | 0 of 4 |
| 18 | `none`, `no-fault` | 15 / 4 / 2 | 2 of 4 |

- **Judging the window on its own didn't cause false alarms.** Run 17 measured the p95 latency (25 ms) and quoted it.
- **Run 18 has no latency figure:** it left `le` out of its p95 query, which returned nothing. Its answer doesn't
  claim that latency was normal, as runs 7 to 9 did.
- **Quotes:** with the final wording, 6 of 15 are flagged over the four runs that gave an answer (14, 15, 17 and 18).
