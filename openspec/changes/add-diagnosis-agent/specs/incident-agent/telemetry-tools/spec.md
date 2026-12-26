## Purpose

The agent's three telemetry tools, for logs, metrics and traces: what each returns, and the rules
that keep their output small, factual and citable, live or replayed.

## ADDED Requirements

### Requirement: Summaries compare the incident with the time before it
Every tool SHALL summarise the incident window against a baseline of the same length just before
it, and SHALL show each row's incident and baseline values side by side.

#### Scenario: A latency that rose
- **WHEN** a route's p95 latency was 5 ms in the baseline and 400 ms in the incident window
- **THEN** the metrics summary shows both values on that route's row

### Requirement: Summaries show what changed
By default a summary SHALL show only rows that changed between baseline and incident, and SHALL say
how many unchanged rows it left out.

#### Scenario: A healthy route
- **WHEN** one route's rate, latency and status codes are the same in both windows
- **THEN** its row is left out, and the summary's count of rows left out includes it

### Requirement: Summaries report facts only
Tool output SHALL hold counts, values, names and IDs taken from the telemetry. It SHALL NOT name a
likely cause, judge a value as too high or too low, or suggest what to look at next.

#### Scenario: A timeout in a log message
- **WHEN** many log lines say an operation didn't complete within a 10 s timeout
- **THEN** the logs summary shows the message and its count, and doesn't call the timeout wrong

### Requirement: Every row can be cited
Every row a tool returns SHALL carry an ID worked out from what the row is about (its service and
its route, template, signal or shape), so the same row gets the same ID whenever it appears and
two different rows in a run never share one. Every trace it mentions SHALL carry its trace ID.

#### Scenario: The same row in two calls
- **WHEN** the logs tool is called twice in one run and both calls return the same template
- **THEN** that template's row has the same ID in both outputs

#### Scenario: Different rows
- **WHEN** a run's tool calls return many different rows
- **THEN** no two different rows share an ID

### Requirement: Output is capped
Each tool call's output SHALL stay under a fixed size. When there is more, it SHALL keep the
largest changes, drop the rest, and say how many rows it dropped.

#### Scenario: A flood of distinct messages
- **WHEN** the incident window holds more message templates than fit under the cap
- **THEN** the summary is under the cap, holds the templates with the largest change, and says how many it dropped

### Requirement: The same telemetry gives the same summary
A summary SHALL depend only on the telemetry, the window and the tool's arguments, so that the
same telemetry read live or from a recording gives identical output.

#### Scenario: A summary from fixed data
- **WHEN** a tool summarises the same telemetry twice with the same arguments
- **THEN** both outputs are identical, row IDs included

### Requirement: The logs tool groups lines by message
The logs tool SHALL return line counts by service and level, then the top message templates.
Each template SHALL show its count in both windows, its level, when it was first seen, its top
exception type and message, the top values of its structured fields, and an example trace ID.

#### Scenario: Many warnings about one entry
- **WHEN** a service logs thousands of warnings from one template, all with the same value in one field
- **THEN** the summary shows that template once, with its count, and that field with one distinct value

#### Scenario: Filtering
- **WHEN** the logs tool is called with a service, a minimum level or text the line must contain
- **THEN** only matching lines are counted

### Requirement: The metrics tool covers a fixed set of signals
The metrics tool SHALL report, per service: HTTP server rate, p95 latency and status codes by
route, with 4xx and 5xx counted apart; HTTP client calls by destination; database operation time,
operations in flight and connections; resilience events by pipeline; and per queue, ready and
unacked messages.

#### Scenario: Errors that are not 5xx
- **WHEN** a route's rate rises only in 404 responses
- **THEN** the summary shows that route's 404 rate in both windows

#### Scenario: Queue state
- **WHEN** a queue has one unacked message for the whole window and none ready
- **THEN** the summary shows the queue's ready and unacked values

### Requirement: Metric rows show a trend
Each metrics row SHALL show the incident window's minimum, maximum and last value and whether the
value rose, fell, held steady or swung up and down during it.

#### Scenario: A value that swings
- **WHEN** calls in flight sit near 1 and jump to about 200 several times in the window
- **THEN** the row shows a maximum near 200 and marks the value as swinging

### Requirement: The traces tool groups traces by shape
The traces tool SHALL group matching traces by shape (the root operation and the operations under
it) and show each shape's count, its p95 duration, the operation that takes most of the time,
errors and exception types, and the query text of a slow database operation, with example trace
IDs. Filters: service, route, minimum duration, status.

#### Scenario: Repeated slow calls in one request
- **WHEN** slow requests each make several calls to a dependency that each end in an exception
- **THEN** one shape shows the repeated call, how many times it repeats, its duration and exception type

#### Scenario: Traces with no parent request
- **WHEN** some traces start at a message consumer instead of an incoming request
- **THEN** they form their own shape, rooted at the consumer

### Requirement: The traces tool shows one trace on request
Given a trace ID, the traces tool SHALL return that trace as a tree of its operations with their
service, duration, status and a fixed short list of attributes, collapsing repeated siblings.

#### Scenario: Opening a cited trace
- **WHEN** the traces tool is called with a trace ID from an earlier summary
- **THEN** it returns that trace's tree, under the output cap
