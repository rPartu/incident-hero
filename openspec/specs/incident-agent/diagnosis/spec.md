# incident-agent/diagnosis Specification

## Purpose

The incident agent's diagnosis: how it is run, what it may touch, the structured answer it gives
and the record each run leaves, so every diagnosis can be graded against an answer key.

## Requirements

### Requirement: A diagnosis is run from the command line
The agent SHALL run as a command-line tool from this repo, outside the lab, with a `diagnose`
command that takes the incident window, either as how far back from now to look or as a start and
end time. It SHALL work the same
whether the lab was started from this repo or from a scenario workspace.

#### Scenario: Diagnosing a scenario lab
- **GIVEN** a scenario has been applied and the lab started from the workspace
- **WHEN** `diagnose --window 10m` is run from this repo
- **THEN** the agent investigates the running lab's telemetry for the last 10 minutes and prints a diagnosis

#### Scenario: No window given
- **WHEN** `diagnose` is run without `--window`
- **THEN** it uses a 10 minute window and says so in its output

#### Scenario: A window given as times
- **WHEN** `diagnose --from <time> --to <time>` is run
- **THEN** the incident window is exactly that range, and the baseline is the same length before it

### Requirement: The agent only reads
The agent SHALL only read telemetry. It SHALL NOT change the running lab, its services, its
broker, its database or its stubbed provider, and SHALL NOT write to the workspace.

#### Scenario: A diagnosis leaves the lab as it was
- **WHEN** a diagnosis runs against a lab
- **THEN** the only requests the agent sends to the lab are telemetry queries through Grafana

### Requirement: The model is chosen in configuration
The model each agent uses and the address of the model server SHALL come from configuration, never
from code, and the default configuration SHALL use a free model running locally. The agent that
investigates and the agent that gives the structured answer SHALL each have their own model setting.

#### Scenario: Switching models
- **WHEN** the configured model name is changed and `diagnose` is run again
- **THEN** the run uses the new model, and its run record names it, with no code change

#### Scenario: A different model for the answer
- **WHEN** only the answering agent's model is changed
- **THEN** the investigation still uses its own model, and the run record names both

### Requirement: The diagnosis is structured
A diagnosis SHALL name one component (a lab service, a dependency seen only from a service such as
the payment provider, the database or the broker, or `none` when nothing is at fault), one category
from a fixed list, a short mechanism, and the evidence it rests on. It SHALL NOT carry a confidence:
how sure the agent is gets measured by how often repeated runs agree. It SHALL be printed and saved
as JSON.

#### Scenario: A complete diagnosis
- **WHEN** a diagnosis finishes
- **THEN** the saved JSON has a component, a category from the list, a mechanism and at least one piece of evidence, and no confidence

#### Scenario: The model answers outside the format
- **WHEN** the model's answer can't be read as a diagnosis, or names a category that isn't on the list
- **THEN** the run is recorded as failed with the model's answer kept, and no diagnosis is saved

### Requirement: A lab with nothing wrong can be diagnosed as such
The fixed list of categories SHALL include `no-fault`, for telemetry that shows a healthy system in the
incident window, not only one that matches the baseline. A `no-fault` diagnosis SHALL name the component `none`,
and SHALL rest on evidence like any other: the quotes that show the lab is healthy. The agent's
instructions SHALL say when to give it, that errors or slowness which the baseline shows too are still a
fault, and that a single unusual data point is not an incident.

#### Scenario: A healthy lab
- **WHEN** the model answers `no-fault`, with the component `none` and evidence from the run's calls
- **THEN** the diagnosis is saved like any other, and graded against an answer key of `none` and `no-fault`

#### Scenario: A fault category without a component
- **WHEN** the model answers a category other than `no-fault` with the component `none`
- **THEN** the run is recorded as failed with the model's answer kept, and no diagnosis is saved

#### Scenario: A component named with no fault
- **WHEN** the model answers `no-fault` with a component other than `none`
- **THEN** the diagnosis is saved with the component `none`, and the run record keeps the component the model named

### Requirement: Evidence cites a query and quotes its result
Each piece of evidence SHALL cite the ID of the tool call it comes from and quote, exactly, one or
more unbroken pieces of that call's output, each on its own line. After the answer, each citation SHALL
be checked. Evidence SHALL be flagged as invented when its call doesn't exist or gave no result, or when
a line of its quote isn't in that call's output. A figure SHALL only match a whole figure.

#### Scenario: Evidence the tools returned
- **WHEN** every piece of evidence cites a call of the run and quotes text found in that call's output
- **THEN** the run record reports no invented evidence

#### Scenario: Invented evidence
- **WHEN** a piece of evidence cites a call that doesn't exist, or quotes a figure that isn't in the cited call's output
- **THEN** the run record lists it as invented, and the diagnosis is still saved

#### Scenario: Evidence from a query without a result
- **WHEN** a piece of evidence cites a query that was refused past the limit, or that failed
- **THEN** the evidence is flagged as invented, whatever it quotes

#### Scenario: Part of a figure
- **WHEN** a quote is `0.9` or `9.3`, and the cited call's output only has `0.95` or `9.3e-05`
- **THEN** the evidence is flagged as invented

### Requirement: Each run leaves a record
Each run SHALL save, next to its diagnosis and outside the workspace, a record of the models, the
window, every tool call with its query and output, which calls were rejected queries, the tokens
used and the duration.

#### Scenario: Reading a run back
- **WHEN** a diagnosis has finished
- **THEN** its run record holds every tool call in order with its query and full output, the model names, the token counts and how long the run took

#### Scenario: A run that is stopped or fails
- **WHEN** a run is stopped, or the model server fails during it
- **THEN** its run record is still saved, with the reason and every tool call made until then, and there is no diagnosis

#### Scenario: Counting rejected queries
- **WHEN** some of a run's queries were rejected by a backend
- **THEN** the run record counts them, per tool, and marks each one

### Requirement: The agent's own telemetry stays out of the lab
The agent SHALL NOT send its own logs, metrics or traces to the lab's telemetry backends, so its
queries never show up in the data it investigates.

#### Scenario: After a diagnosis
- **WHEN** a diagnosis has run against the lab
- **THEN** the lab's Loki, Prometheus and Tempo hold no telemetry from the agent

### Requirement: A missing model server or lab is reported plainly
When the model server or Grafana's MCP server can't be reached, the agent SHALL stop with a message that names
what it couldn't reach and its address, and a non-zero exit code, without saving a diagnosis.

#### Scenario: The model server is not running
- **WHEN** `diagnose` is run with the model server stopped
- **THEN** it exits non-zero with a message naming the model server's address

#### Scenario: The lab is not running
- **WHEN** `diagnose` is run with no lab running
- **THEN** it exits non-zero with a message naming the MCP server's address

### Requirement: The agent is asked for its findings
An agent that has used up its queries SHALL be asked for its findings and SHALL NOT be offered any more
queries. The findings of every investigation SHALL be given to the agent that answers, and kept in the run
record.

#### Scenario: The queries run out
- **WHEN** the agent has made as many queries as a run allows and would go on querying
- **THEN** it is asked for its findings with no query tools on offer, and what it writes is in the run record

#### Scenario: The agent stops by itself
- **WHEN** the agent writes its findings with queries left
- **THEN** the investigation ends there, and it isn't asked again

#### Scenario: Several queries at once
- **WHEN** the agent asks for more queries in one turn than it has left
- **THEN** those past the limit are refused and recorded as such, and the agent is then asked for its findings

#### Scenario: The agent never writes its findings
- **WHEN** the agent keeps asking for queries after it was asked for its findings
- **THEN** the investigation is stopped after a few more turns, and the diagnosis is still made, from the query results alone
