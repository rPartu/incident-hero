# Notes

## Task 5.1: tuning the seed (2026-12-24)

Machine: the cloud container used for this change, 4 cores and 15 GB RAM, Docker on Linux. The
lab was started from a missing-index workspace, with baseline load (20 payments/s across 50
accounts). Latency is the p95 of `http_server_request_duration_seconds` over 2 minutes.

| Rows seeded | Seed time | ledger `POST /entries` p95 | payments `POST /payments` p95 | Postgres CPU | 5xx |
|---|---|---|---|---|---|
| 0 (baseline) | - | 5-8 ms | 23-24 ms | low | none |
| 1,000,000 | 12 s | 48-49 ms | 49-53 ms | 177% | none |
| 1,500,000 | (+500k by hand) | 50-135 ms, settling at 51 ms | 71-159 ms | 210% | none |
| 2,000,000 | (+500k by hand) | 230-480 ms over 10 min | 240-740 ms | 310-330% | none |
| 2,000,000, second run (one seed, fresh lab) | 26 s | 2.2-3.9 s over 9 min, not settling | 2.2-4.2 s | 312% | none |
| **1,750,000** (task 6.1, same lab after a truncate) | about 25 s | 0.9 s at 3 min, then 0.3-0.6 s | 0.4-2.0 s, then 0.4-0.6 s | 328% | none |
| 3,000,000 | 80 s | 3.7 s, then 6.4 s, then 9.9 s, still climbing | 10 s (the client's limit) | 333% | payments 6-12/s |

- **First chosen: 2,000,000 rows.** In the tuning run, p95 was in the hundreds of milliseconds and
  the lab stayed usable. But a second run (task 6.1: one seed into a fresh lab) swung between 2
  and 4 s. 2 million sits on the edge where Postgres runs out of CPU, and small differences
  between runs push it over. The jump from 1.5 to 2 million rows fits the table outgrowing
  Postgres's 128 MB of shared buffers (about 145 MB at 1.5 million, 195 MB at 2 million).
- **Then chosen: 1,750,000 rows.** It settles at 0.3-0.6 s with no errors, in the range the
  design aimed for, with more headroom. On a machine with more cores the
  symptom is milder, and on fewer cores it is stronger.
- **3,000,000 rows tipped the lab over.** Each lookup took about 0.6 s on two parallel workers
  (a sequential scan of 292 MB), which is more CPU at 20 lookups/s than 4 cores have. Requests
  queued until Postgres refused new connections ("sorry, too many clients already"). After that,
  truncating the table and triggering again both failed, so the lab could only be recovered with
  a reset.
- **Duplicates appeared within 3 minutes at 3,000,000 rows** (47 keys with two entries each),
  from payments-api retrying slow ledger calls. At 2,000,000 and 1,750,000 rows there were none within 10 minutes:
  the retries only start once a call takes more than 10 s. So the double-booking side effect
  shows only when the fault gets worse, or after long enough.
- The settlement dead-letter queue showed 7 messages in the 1.75 million run. That came from the
  tuning, not the fault: truncating `entries` while settlements were queued left them with no
  entry to settle. A clean run (task 7.1) should show 0.
- The first seed failed with "integer out of range" (`n * 7919` overflows an integer for large
  `n`). The insert is a single statement, so nothing was written, and psql's error reached the
  harness's message as the design intended.

### Does the DB span carry the SQL text?
Yes. ledger-api's Npgsql spans are named `postgresql` and carry `db.query.text` and
`db.namespace=ledgerdb`. In a slow trace, the lookup span
(`SELECT ... FROM entries AS e WHERE e."IdempotencyKey" = @entry_IdempotencyKey LIMIT 2`) took
214 ms of the 233 ms `POST /entries`, while the `INSERT` took 18 ms. The span name tells nothing on
its own, so the answer key and the runbook should point at `db.query.text`. The design's runbook
decision stands as written.

## Task 7.1: the proposal's Check, end to end (2026-12-24)

Same 4-core machine, starting from no workspace and no ledger volume, with the seed at 1,750,000
rows.

1. **Apply and baseline.** `apply missing-index` built the workspace from commit d137326. The lab
   started from it on a fresh volume, and the defect's migration ran. Baseline after 4 minutes:
   ledger `POST /entries` p95 4.9 ms, payments p95 22.8 ms, 20 entries/s, no 5xx.
2. **Trigger.** `trigger missing-index` ran `seed.sql` in 27 s. ledger p95 spiked to 1.18 s at 2
   minutes, then settled at 0.21-0.24 s (4, 6 and 8 minutes). payments p95 was 0.23-0.32 s.
   There were no 5xx, both settlement queues stayed at 0, and no duplicate keys were recorded. In
   a sampled trace, the idempotency-key lookup's `postgresql` span took 222 ms of the 225 ms
   `POST /entries`; the `INSERT`, the settle lookup by `Id` and the `UPDATE` took about 2 ms each.
   The 7 dead-lettered settlements seen in task 6.1 did not happen here, which confirms they came
   from the truncate.
3. **Fix.** No duplicates were recorded at this size, so to exercise the cleanup, two duplicated
   keys were added by hand as in task 4.2 (three rows with the middle one settled, and two
   unsettled rows). Then `fix.patch` was applied in the workspace and the lab restarted. The
   migration ran on the 1.77 million-row table in about 8.5 s: 4.3 s for the cleanup and 4.2 s
   for `CREATE UNIQUE INDEX`. It kept the settled row and the latest row. Five minutes later,
   ledger p95 was 4.8 ms and payments p95 20.6 ms, back to baseline. `EXPLAIN` of the lookup
   showed `Index Scan using "IX_entries_IdempotencyKey"`.
4. **Reset.** With the lab stopped, `reset` removed the workspace and the ledger volume, leaving no
   volumes at all. A lab started from main then had only main's two migrations, all four indexes
   on `entries` (`IX_entries_IdempotencyKey` included), no seeded or hand-made rows, and ledger
   p95 6.8 ms.

Found while checking: EF Core writes durations of a second or more with a thousands separator
(`Executed DbCommand (4,154ms)`), so the slow-command LogQL in the answer key and the runbook
missed exactly the slowest commands. Both now match `\([0-9][0-9,]{2,}ms\)`. The answer key's
latency ranges were widened to cover both measured runs (0.2-0.6 s), and its migration time
corrected to about 9 s.
