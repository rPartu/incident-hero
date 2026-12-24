# Runbook: a service is slow or failing because something it calls is slow

Use this when a service's latency or error rate jumps and the cause may be a downstream HTTP call:
another service, or a third party. It says what to look at, and how to tell a slow dependency from
one that is down and from a slow database.

The queries take two parameters:
- `<service>`: the service whose requests are slow or failing, as `service_name` in the telemetry
  (for example `payments-api`);
- `<port>`: the port of the dependency it calls. To list what the service calls, and how often:

  ```promql
  sum by (server_address, server_port) (rate(http_client_request_duration_seconds_count{service_name="<service>"}[5m]))
  ```

  One of the ports is the telemetry collector, which every service sends its telemetry to.

All queries run in Grafana (<http://localhost:3000>), under Explore.

## Symptoms

On the **Incident Hero overview** dashboard. Its panels use 5-minute rates, so they take a few
minutes to settle after a change:
- **p95 latency** of `<service>` rises and then flattens at one value. A flat line usually means
  requests are being cut off at some timeout, or that the top bucket of the latency histogram
  (10 s) has been reached.
- **Error rate** of `<service>` climbs, while its **request rate** stays the same: the load keeps
  coming, and the service fails it.
- The services that `<service>` calls *after* the slow call see no change in latency, and possibly
  less traffic.
- Queues don't back up, unless their consumers make the same call.

## Where to look

### Metrics (Prometheus)

How long calls to the dependency take, at the 95th percentile:

```promql
histogram_quantile(0.95, sum by (le) (rate(http_client_request_duration_seconds_bucket{service_name="<service>",server_port="<port>"}[5m])))
```

Calls per second, split by how they ended. Successful calls have no `error_type`.
`TaskCanceledException` means the caller gave up waiting (a timeout); `HttpRequestException` means
the call failed to connect or was refused:

```promql
sum by (error_type) (rate(http_client_request_duration_seconds_count{service_name="<service>",server_port="<port>"}[1m]))
```

Calls in flight. It rises when calls take longer than they arrive; a sudden spike means a pile of
calls was let through at once:

```promql
sum(http_client_active_requests{service_name="<service>",server_port="<port>"})
```

What the caller's resilience pipelines (Polly: timeouts, retries, circuit breaker) did, per
minute. Each HTTP client has its own pipeline, named after the client:

```promql
sum by (pipeline_name, event_name) (increase(resilience_polly_strategy_events_total{service_name="<service>"}[1m]))
```

When all is well, only `PipelineExecuting` shows. `OnTimeout` counts attempts cut off by a timeout,
`OnRetry` counts retries, and `OnCircuitOpened`, `OnCircuitHalfOpened` and `OnCircuitClosed` show
the circuit breaker stopping calls and letting them through again. A breaker that keeps opening and
closing lets a burst of calls through each time.

### Logs (Loki)

The service's errors:

```logql
{service_name="<service>"} | detected_level="error"
```

An open circuit breaker shows as `BrokenCircuitException`, "The circuit is now open and is not
allowing calls". That says the breaker is open, not why. Polly's own log of each attempt says why:

```logql
{service_name="<service>"} |= "Execution attempt" |= "timeout"
```

Each line names the pipeline, the attempt number and how long it ran, and states the timeout that
cut it off. The circuit breaker's events:

```logql
{service_name="<service>"} |= "Circuit"
```

A dependency outside the lab (a third party) logs nothing here: it can only be seen from the
caller's side.

### Traces (Tempo)

Requests that waited on the dependency for more than a second:

```traceql
{resource.service.name="<service>" && span.server.port=<port> && duration > 1s}
```

Open one. Under the request's server span are the client spans to `<port>`, one per attempt. Look
at how long each one lasts, how they end (an exception, or a status code), and how many there are:
the request's total time is roughly the attempts added up, plus the delays between them.

## Telling it apart from look-alikes

- **The dependency is down, not slow.** Calls fail fast: `error_type` is `HttpRequestException`
  (or a 5xx status code), client spans are short, and `OnTimeout` stays at 0. Latency of
  `<service>` may even drop. A slow dependency shows the opposite: `TaskCanceledException`,
  client spans as long as the timeout, and calls in flight rising.
- **A slow database.** Client calls to `<port>` stay fast, while database operations slow down:

  ```promql
  histogram_quantile(0.95, sum by (le, service_name) (rate(db_client_operation_duration_seconds_bucket[5m])))
  ```

  and in traces the database spans are the long ones:

  ```traceql
  {span.db.system.name="postgresql" && duration > 200ms}
  ```

- **The service itself is slow.** The time is in the server span, not in its client spans, and
  every route slows down, including those that make no outgoing call.
- **Only some requests fail fast.** An open circuit breaker fails most requests at once, so the
  incident can look like an outage. The slow tail (requests that took as long as the timeout, or a
  multiple of it) and the breaker's open/close cycle in the Polly events say the dependency is slow
  rather than down.
