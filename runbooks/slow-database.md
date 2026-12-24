# Runbook: a service is slow because its database calls are slow

Use this when a service's latency rises and the time may be going into its database rather than
into its own code or an HTTP call. It says how to confirm that the database is where the time
goes, how to find the query, and how to tell the usual causes apart.

The queries take one parameter, `<service>`: the service whose requests are slow, as
`service_name` in the telemetry (for example `ledger-api`). In this lab only ledger-api uses a
database (Postgres, through EF Core and Npgsql).

All queries run in Grafana (<http://localhost:3000>), under Explore.

## Symptoms

On the **Incident Hero overview** dashboard. Its panels use 5-minute rates, so they take a few
minutes to settle after a change:
- **p95 latency** of `<service>` rises, and so does the latency of every service that waits on it.
- **Error rate** often stays at 0 at first. Slow queries still succeed, until something upstream
  times out, or the database runs out of capacity.
- **Request rate** is unchanged, unless the slowdown is caused by more traffic (see below).

## Is the time in the database?

How long the service's database operations take, at the 95th percentile. If this rises with the
service's latency, the time is in the database:

```promql
histogram_quantile(0.95, sum by (le) (rate(db_client_operation_duration_seconds_bucket{service_name="<service>"}[5m])))
```

Operations in flight and connections held. Both rise when queries queue behind each other:

```promql
sum(db_client_operation_npgsql_executing{service_name="<service>"})
```

```promql
sum(db_client_connection_count{service_name="<service>"})
```

Which routes are slow. A route that also uses the database but stays fast narrows down which query
is at fault:

```promql
histogram_quantile(0.95, sum by (le, http_route) (rate(http_server_request_duration_seconds_bucket{service_name="<service>"}[5m])))
```

The database metrics carry no label for the query, so they say *that* the database is slow, not
*which* query. Logs and traces say which.

## Which query?

### Logs (Loki)

EF Core logs every command with how long it took ("Executed DbCommand (12ms)") and its SQL, with
parameter values hidden. The commands that took 100 ms or more:

```logql
{service_name="<service>"} |~ "Executed DbCommand \\([0-9][0-9,]{2,}ms\\)"
```

and how many per minute:

```logql
sum(count_over_time({service_name="<service>"} |~ "Executed DbCommand \\([0-9][0-9,]{2,}ms\\)" [1m]))
```

If one statement accounts for most of the lines, that is the query to look at. If every statement
is slow, the database as a whole is the problem (see below).

### Traces (Tempo)

The slow database spans:

```traceql
{resource.service.name="<service>" && span.db.system.name="postgresql" && duration > 200ms}
```

Open one. Each query is a span named `postgresql` under the request's server span. The name says
nothing more, but the `db.query.text` attribute holds the SQL. Compare its duration with the
request's: if one query takes most of the request, the problem is there. To search by the SQL
itself:

```traceql
{span.db.system.name="postgresql" && span.db.query.text=~".*<table or column>.*" && duration > 200ms}
```

## What makes a query slow

With the query in hand, the code says why it is slow: the query's `WHERE` clause, and how the
schema serves it. In an EF Core service that means the model (`OnModelCreating`), the migrations,
and the snapshot of the current model in `Migrations/`. Read migrations newest first: a recent
schema change is a common cause.

- **It reads more rows than it needs.** A lookup on columns that no index covers can only be
  answered by reading the whole table. Its time grows with the table, so it can be fine for months
  and then degrade after an import or a growth spurt, with no code change at that moment. Signs:
  one query is slow every time it runs, not just sometimes; it filters on a column that no index
  in the model or migrations covers; and `EXPLAIN` of the query shows a `Seq Scan` (or `Parallel
  Seq Scan`) on a large table. `EXPLAIN` without `ANALYZE` only shows the plan and runs nothing.
  An index can also exist and be unusable, for example when the query wraps the column in a
  function such as `lower()`.
- **It waits for locks.** Writes to the same rows queue behind each other. Signs: the slow query
  is an `UPDATE`, `DELETE` or `SELECT ... FOR UPDATE` on rows other requests also touch; its time
  varies widely, sometimes fast, sometimes very slow; and the database's CPU stays low while it
  waits.
- **It runs too often.** Many small queries per request (one per item in a list) add up. Signs:
  each query is fast, but traces show dozens of database spans under one request.
- **Connections run out.** When every pooled connection is busy, new queries wait for one before
  they even start. Signs: connections held sit at the pool's maximum
  (`db_client_connection_max`), and request time exceeds the sum of the database spans in it.

## Telling it apart from look-alikes

- **More traffic, not slower queries.** The request rate of `<service>` or its callers has gone
  up. The same queries now compete for the same database. Check the request rate panel before
  blaming a query.
- **A slow dependency over HTTP.** The time is in client spans to another service or a third
  party, not in database spans. See [slow-dependency.md](slow-dependency.md).
- **Retries multiplying load.** A caller that times out and retries sends the same work again
  while the first attempt still runs. Its resilience pipeline shows `OnRetry` and `OnTimeout`
  events:

  ```promql
  sum by (pipeline_name, event_name) (increase(resilience_polly_strategy_events_total[5m]))
  ```

  Retries can be what tips a slow database over, but they don't make a fast database slow: look
  for what made the first attempt slow.
- **The service itself is slow.** The time is in the server span, outside the database spans,
  and every route slows down, including ones that don't touch the database.
- **The database host is busy.** Every query is slower, not just one, and the slow ones are
  spread across statements in the logs above. The cause is then outside the query: another load
  on the same database, or the host's CPU or disk.
