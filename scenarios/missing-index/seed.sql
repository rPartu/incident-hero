-- Loads a year of settled historical entries into the ledger, as a data import would. The harness
-- runs this with psql inside the lab's Postgres container (see PostgresTrigger). The values look like
-- ordinary ledger data: the rows mustn't hint at what the investigator is looking for.
\set rows 2000000

INSERT INTO entries ("Id", "IdempotencyKey", "AccountId", "AmountMinor", "Currency", "CreatedAtUtc", "SettledAtUtc")
SELECT gen_random_uuid(),
       'import-' || n,
       'acc-' || (n % 5000),
       100 + (n::bigint * 7919) % 99900,
       (ARRAY['GBP', 'EUR', 'USD'])[1 + n % 3],
       created,
       created + interval '2 minutes'
FROM generate_series(1, :rows) AS n,
     LATERAL (SELECT now() - interval '365 days' + (n::double precision / :rows) * interval '365 days' AS created) AS t;

-- Refresh the planner's statistics now rather than whenever autovacuum gets to it, so the lab
-- behaves the same straight after the import.
ANALYZE entries;
