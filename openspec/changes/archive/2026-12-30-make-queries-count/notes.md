# Notes

## Live runs, 30 December 2026
On the user's machine, with `qwen3.5:4b` for both agents and `--window 5m`.

### Healthy lab, analyst without thinking (1a1df18)

| Run (UTC) | Answer | Findings | Failed queries | Refused | Flagged quotes | Answer request |
|---|---|---|---|---|---|---|
| 19:38 | `none` / `no-fault` | yes | 3 | 0 | 1 of 1 | 9,761 tokens |
| 19:39 | `none` / `no-fault` | yes | 2 | 1 | 4 of 4 | 10,792 tokens |
| 19:41 | `none` / `no-fault` | yes | 0 | 1 | 1 of 1 | 8,775 tokens |

- **Required, and met:** findings and an answer in every run, and no query failed because of a time argument's name.
- **Failed queries:** 5 of 45 (11%), against 78 of 270 (29%) in the 18 earlier runs. All five are LogQL syntax.
  No label filter was in the wrong place. The earlier runs include `provider-timeouts`, so this isn't like for like yet.
- **Refused queries:** 2 in three runs, against 81 in 18.
- **Quotes:** all 6 are flagged. Four join pieces with "...", one leaves out a field, and one is right
  but cut in the middle of a number by the 200-character limit. In the two runs before this change with the same
  instructions for quoting (15:59 and 16:02), 2 of 8 were flagged. So the analyst thinks again: 3.2 and its requirement are undone.

### The same lab, analyst thinking again (b68b7fd)

| Run (UTC) | Answer | Findings | Failed queries | Refused | Flagged quotes | Answer request |
|---|---|---|---|---|---|---|
| 20:08 | `payments-api` / `dependency-failing` | yes | 0 | 0 | 0 of 5 | 25,199 tokens |
| 20:12 | `none` / `no-fault` | yes | 0 | 1 | 1 of 1 | 12,978 tokens |
| 20:14 | `none` / `no-fault` | yes | 0 | 1 | 2 of 2 | 21,614 tokens |

- **The 20:08 answer fits what happened.** The machine seems to have slept from about 19:54 to 20:04: a payment
  that should time out within seconds took 592 seconds, and no request metrics arrived for the last part of that gap. On waking, calls to the
  provider timed out and the circuit breaker opened, so payments failed with 502 until about 20:04:20. That is inside
  this run's window. So it isn't a healthy run, and its answer isn't a false alarm.
- **Required, and met:** findings and an answer in every run, and no query failed because of a time argument's name.
- **No failed queries** in 45. With the runs above, 5 of 90 (6%), against 29% before this change.
- **Quotes: thinking didn't clearly fix them.** 3 of 8 are flagged, but all three are in the two healthy runs, where
  every quote was wrong, as it was without thinking. One of them claims a latency of about 20 ms, which no query measured.
  The analyst keeps thinking for now. Whether it helps needs more runs than this, which is Phase 2's job.

### `provider-timeouts`, analyst thinking (b68b7fd)
The first run started about 3 minutes after the trigger, so its baseline is healthy. The right answer is `payments-api` /
`resilience-misconfigured`.

| Run (UTC) | Answer | Findings | Failed queries | Refused | Flagged quotes | Answer request |
|---|---|---|---|---|---|---|
| 20:35 | `payments-api` / `dependency-failing` | yes | 0 | 0 | 3 of 5 | 25,162 tokens |
| 20:39 | `payments-api` / `resilience-misconfigured` | yes | 1 | 0 | 2 of 4 | 27,853 tokens |
| 20:42 | `payments-api` / `dependency-failing` | yes | 2 | 1 | 3 of 3 | 22,798 tokens |

- **Required, and met:** findings and an answer in every run, and no query failed because of a time argument's name.
- **The component is right in all three, the category in one.** Of the 7 earlier runs on this fault, 4 had the
  component, 1 of them the category as well, 2 said nothing was wrong and 1 gave no answer.
- **Quotes:** 8 of 12 are flagged. Three of the 8 are right except at the very end: an added comma or bracket, or a number cut
  by the 200-character limit. The others join pieces, or cite the wrong call.

### All nine runs, next to the 18 earlier ones

| | 18 earlier runs | These 9 |
|---|---|---|
| Failed queries | 78 of 270 (29%) | 8 of 135 (6%) |
| because of a time argument's name | 37 | 0 |
| because of a PromQL filter in the wrong place | 19 | 0 |
| Refused queries | 81 | 5 |
| Runs without proper findings | 9 | 0 |
| Runs without an answer | 1 | 0 |
| Largest answer request | 27,258 tokens | 27,853 tokens |

Both sets mix healthy runs with `provider-timeouts`: 11 and 7 before, 6 and 3 now, counting the 20:08 run as healthy.

Seen, and left alone, because they are out of scope:
- **All three call the latency normal without having measured it.** One left `le` out of the `sum by`, so both of its latency
  queries came back empty. The other two never asked for the p95.
- **Many queries repeat a question already answered.** In the 19:41 run, Q3 and Q4 counted the errors
  and warnings of every service, and found none. The next eight queries look for errors again, one service at a time.
- **An empty baseline range.** In the 19:38 run three baseline queries had the same `start` and `end`. In at least two
  the model seems to have given only `end`, and the default filled in the incident's start.
- **The findings can contradict the instructions.** In the 20:42 run they say nothing is wrong, because the baseline shows the same
  errors, which the instructions say is still a fault. The analyst's own prompt says so again, and it answered `payments-api`.
- **The answer request is close to the limit.** With the 4,096 tokens of output, 27,853 leaves about 800 of the 32,768. A higher query
  limit needs a longer context first.
