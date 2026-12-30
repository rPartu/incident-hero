# Spec Delta

## ADDED Requirements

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

## MODIFIED Requirements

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
