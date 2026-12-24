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
| 3,000,000 | 80 s | 3.7 s, then 6.4 s, then 9.9 s, still climbing | 10 s (the client's limit) | 333% | payments 6-12/s |

- **Chosen: 2,000,000 rows.** p95 is in the hundreds of milliseconds and the lab stays usable. It
  sits close to the point where Postgres runs out of CPU. On a machine with more cores the
  symptom is milder, and on fewer cores it is stronger.
- **3,000,000 rows tipped the lab over.** Each lookup took about 0.6 s on two parallel workers
  (a sequential scan of 292 MB), which is more CPU at 20 lookups/s than 4 cores have. Requests
  queued until Postgres refused new connections ("sorry, too many clients already"). After that,
  truncating the table and triggering again both failed, so the lab could only be recovered with
  a reset.
- **Duplicates appeared within 3 minutes at 3,000,000 rows** (47 keys with two entries each),
  from payments-api retrying slow ledger calls. At 2,000,000 rows there were none in 10 minutes:
  the retries only start once a call takes more than 10 s. So the double-booking side effect
  shows only when the fault gets worse, or after long enough.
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
