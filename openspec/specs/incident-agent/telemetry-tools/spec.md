# incident-agent/telemetry-tools Specification

## Purpose

The agent's three query tools, for logs, metrics and traces: the agent writes the queries, and
the tools run them, report errors so the agent can correct them, and keep each result small and
citable.

## Requirements

### Requirement: The agent writes its own queries
The agent SHALL have one tool per telemetry backend: logs (LogQL), metrics (PromQL) and traces
(TraceQL, or a trace ID). Each tool SHALL run the query the agent wrote, unchanged, over the time
range the agent gives, or the incident window when it gives none.

#### Scenario: A query of the agent's own
- **WHEN** the agent calls the metrics tool with a PromQL expression and no time range
- **THEN** that expression runs as written over the incident window

#### Scenario: Comparing with before the incident
- **WHEN** the agent calls a tool with a time range that ends where the incident window starts
- **THEN** the query runs over that earlier range

### Requirement: A rejected query comes back as the backend's error
When a backend rejects a query, the tool SHALL return, as its result, the backend's error message
and the query that caused it, marked as a query error, so the agent can correct the query and try
again. A rejected query SHALL NOT end the run.

#### Scenario: A LogQL syntax error
- **WHEN** the agent sends a LogQL query with a syntax error
- **THEN** the result says the query was rejected, quotes Loki's message and the query, and the run goes on

### Requirement: An empty result is not an error
A query that the backend accepted but that matched nothing SHALL return a result saying so, with
the time range it covered, worded differently from a query error.

#### Scenario: A service with no errors
- **WHEN** the agent asks for error lines from a service that logged none in the window
- **THEN** the result says the query matched nothing between the window's start and end

### Requirement: Slow or failing backends are reported, not hidden
When a backend takes longer than a fixed time or fails for a reason other than the query, the tool
SHALL return a result that says which, so the agent can narrow the query or move on.

#### Scenario: A query that takes too long
- **WHEN** a log query over a large window takes longer than the tool's time limit
- **THEN** the result says the query timed out and suggests a narrower selector or range

### Requirement: Log lines are folded and limited
A log query SHALL return at most a fixed number of entries, newest first, folding lines from one
service with the same level and message template (or the same message, when there is no template)
into one entry with a count and the distinct values of its fields, and SHALL say when more lines
matched than it read.

#### Scenario: A flood of identical warnings
- **WHEN** a log query matches thousands of lines with the same message
- **THEN** the result shows that message once with its count among the lines read and the values of its fields, and says more lines matched

### Requirement: Series are summarised, not listed point by point
A metric result, from PromQL or from a LogQL metric query, SHALL show each series' labels, its
minimum, maximum, mean and last value, and a dozen evenly spaced values, for at most a fixed number
of series, ordered by largest value, and SHALL say how many series it left out.

#### Scenario: A rate per route
- **WHEN** the agent asks for request rate by route and status code
- **THEN** each route and status code is one row with its statistics and its spaced values

### Requirement: Trace searches list traces and the spans that matched
A TraceQL search SHALL return at most a fixed number of traces, each with its trace ID, root
service and operation, duration, and the spans that matched with their service, operation,
duration and status.

#### Scenario: Searching for slow requests
- **WHEN** the agent searches for root spans longer than 9 s
- **THEN** the result lists matching traces with their IDs and durations

### Requirement: One trace on request
Given a trace ID, the traces tool SHALL return that trace as a tree of its spans, each with its
service, operation, duration, status and attributes, leaving out resource attributes that are the
same on every span of a service and collapsing repeated siblings.

#### Scenario: Opening a trace from a log line
- **WHEN** the traces tool is called with a trace ID taken from a log line
- **THEN** it returns that trace's tree, under the output cap

### Requirement: Output is capped
Each tool call's output SHALL stay under a fixed size, cutting the least significant rows first,
and SHALL say what it cut.

#### Scenario: A result too large for the cap
- **WHEN** a query returns more than fits under the cap
- **THEN** the output is under the cap and ends by saying how many rows or lines were cut

### Requirement: Each call can be cited
Each tool call in a run SHALL get an ID, in call order, shown at the top of its output, so the
diagnosis can cite the call its evidence comes from.

#### Scenario: Two calls in one run
- **WHEN** the agent makes two tool calls
- **THEN** their outputs start with `Q1` and `Q2`

### Requirement: The tools reach only the query APIs
The tools SHALL take a query and a time range, never a URL or path, and SHALL only send read
requests to the logs, metrics and traces query APIs behind Grafana.

#### Scenario: A query that tries to reach elsewhere
- **WHEN** the agent puts a URL or a path into a query
- **THEN** it is sent to the backend as query text, and the backend rejects it or matches nothing

### Requirement: The same data and query give the same output
A tool's output SHALL depend only on the backend's response, so that the same response always
gives the same text.

#### Scenario: Formatting a fixed response
- **WHEN** the same backend response is formatted twice
- **THEN** both outputs are identical

### Requirement: The agent is told what telemetry exists
At the start of a run, the agent SHALL be given a list, read from the backends, of the log labels
and fields, metric names and trace attributes present in the lab, so it can write queries without
guessing names.

#### Scenario: Metric names
- **WHEN** a run starts against the lab
- **THEN** the agent's instructions list the metric names Prometheus holds, under a size cap
