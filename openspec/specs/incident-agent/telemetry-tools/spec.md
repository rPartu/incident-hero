# incident-agent/telemetry-tools Specification

## Purpose

The agent's query tools, for logs, metrics and traces, which it gets from the lab's Grafana MCP server:
the agent writes the queries, failed calls come back as text so it can correct them, and each
result is small and citable.

## Requirements

### Requirement: The agent writes its own queries
The agent SHALL query logs (LogQL), metrics (PromQL) and traces (TraceQL, or a trace ID) through the
tools of Grafana's MCP server. The query the agent wrote SHALL run unchanged, over the time range the
agent gives, or the incident window when it gives none.

#### Scenario: A query of the agent's own
- **WHEN** the agent calls the metrics tool with a PromQL expression and no time range
- **THEN** that expression runs as written over the incident window

#### Scenario: Comparing with before the incident
- **WHEN** the agent calls a tool with a time range that ends where the incident window starts
- **THEN** the query runs over that earlier range

### Requirement: Output is capped
Each tool call's output SHALL stay under a fixed size, and SHALL say when it was cut and how long the
whole result was.

#### Scenario: A result too large for the cap
- **WHEN** a query returns more than fits under the cap
- **THEN** the output is cut at the cap and ends by giving the full length

### Requirement: Each call can be cited
Each tool call in a run SHALL get an ID, in call order, shown at the top of its output, so the
diagnosis can cite the call its evidence comes from.

#### Scenario: Two calls in one run
- **WHEN** the agent makes two tool calls
- **THEN** their outputs start with `Q1` and `Q2`

### Requirement: The lab offers its telemetry over MCP
The lab SHALL run Grafana's MCP server, at a pinned version and a fixed local port, connected to the
lab's Grafana.

#### Scenario: Connecting to a running lab
- **WHEN** the lab is running and the agent starts
- **THEN** it connects to the MCP server and finds the query tools it needs

### Requirement: The tools only read telemetry
The MCP server SHALL run with its write tools off and only its logs, metrics and traces tools on. The
agent SHALL be given only the few of them it needs.

#### Scenario: Tools offered to the model
- **WHEN** a run starts
- **THEN** the model is offered only tools that query logs, metrics and traces

### Requirement: A failed call comes back as text
When a tool call fails, for example because a backend rejects the query, the agent SHALL get the error
message as the call's result, marked as an error, and the run SHALL go on.

#### Scenario: A PromQL syntax error
- **WHEN** the agent sends a PromQL query with a syntax error
- **THEN** the result is marked as an error and has Prometheus's message, and the agent can try again

### Requirement: The agent is told how to query
The agent's instructions SHALL show how to query each backend, including how to count errors and
warnings by message and how to filter a metrics query by service, and SHALL NOT name any fault, scenario
or fix.

#### Scenario: A flood of identical errors
- **WHEN** a service logs the same error thousands of times
- **THEN** the counting query from the instructions returns that message once, with its count

#### Scenario: One service's requests
- **WHEN** the filtered metrics query from the instructions runs against a running lab
- **THEN** it returns the request rate of that service only

### Requirement: Every tool names its time range the same way
Every tool that takes a time range SHALL offer it to the model as `start` and `end`, whatever the MCP
server calls those arguments, and SHALL offer no other name for them. The agent's instructions SHALL use
the same two names.

#### Scenario: Tools offered to the model
- **WHEN** a run starts
- **THEN** the metrics, log and trace search tools each take `start` and `end`, and none of them takes a time range under another name

#### Scenario: The same time range on two tools
- **WHEN** the agent gives the metrics tool and the log tool the same `start` and `end`
- **THEN** both queries run over that range

#### Scenario: Reading the time range in the run record
- **WHEN** a run has finished
- **THEN** each metrics, log or trace search that ran is recorded with its `start` and `end`, including when the agent left them out and the incident window was used

### Requirement: A missing tool is reported plainly
When the MCP server doesn't offer a tool the agent needs, the agent SHALL stop before investigating, with a
message that names the tool and the server's address, and a non-zero exit code.

#### Scenario: A tool renamed in a new version of the server
- **WHEN** `diagnose` is run and the server offers no tool called `query_loki_logs`
- **THEN** it exits non-zero with a message naming `query_loki_logs` and the MCP server's address, and no query is made
